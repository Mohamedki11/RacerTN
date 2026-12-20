using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

// RacerTN > Voices > Trim Silences
// Cuts the dead air at the start and end of every .wav voice file in the selected folder
// (or Assets/Audio/Voices if no folder is selected), so lines follow each other naturally.
// Originals are copied first to <project>/VoiceBackups/<date>/ (outside Assets, so Unity ignores them).
// Safe to run again: files that are already trimmed are left alone. Use it for every new mission.
public static class VoiceTrimmer
{
    const float ThresholdDb = -45f;   // quieter than this counts as silence
    const float LeadPad = 0.06f;      // seconds kept before the first sound
    const float TailPad = 0.15f;      // seconds kept after the last sound

    [MenuItem("RacerTN/Voices/Trim Silences (selected folder)")]
    static void Run()
    {
        string folder = SelectedFolder() ?? "Assets/Audio/Voices";
        if (!AssetDatabase.IsValidFolder(folder))
        {
            EditorUtility.DisplayDialog("Trim Silences", "Select the voices folder in the Project window first.", "OK");
            return;
        }

        string[] files = Directory.GetFiles(folder, "*.wav", SearchOption.AllDirectories);
        if (files.Length == 0)
        {
            EditorUtility.DisplayDialog("Trim Silences", $"No .wav files in {folder}.", "OK");
            return;
        }
        if (!EditorUtility.DisplayDialog("Trim Silences",
                $"Trim the silence at the start and end of {files.Length} .wav files in {folder}?\n\nOriginals are backed up in the VoiceBackups folder next to Assets.",
                "Trim", "Cancel"))
            return;

        string backupRoot = Path.Combine("VoiceBackups", DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"));
        int trimmed = 0, skipped = 0;
        double saved = 0;
        try
        {
            for (int i = 0; i < files.Length; i++)
            {
                string f = files[i].Replace('\\', '/');
                EditorUtility.DisplayProgressBar("Trim Silences", Path.GetFileName(f), (float)i / files.Length);
                if (TrimFile(f, backupRoot, out double cut, out string info)) { trimmed++; saved += cut; }
                else skipped++;
                Debug.Log($"[Voice Trimmer] {Path.GetFileName(f)}: {info}");
            }
        }
        finally { EditorUtility.ClearProgressBar(); }

        AssetDatabase.Refresh();
        EditorUtility.DisplayDialog("Trim Silences",
            $"Trimmed {trimmed} files ({saved:0.0} seconds of silence removed in total).\n{skipped} were already fine or not readable (see the Console).",
            "OK");
    }

    static bool TrimFile(string path, string backupRoot, out double cutSeconds, out string info)
    {
        cutSeconds = 0;
        byte[] b = File.ReadAllBytes(path);
        if (b.Length < 44 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF" || Encoding.ASCII.GetString(b, 8, 4) != "WAVE")
        { info = "not a normal WAV, skipped"; return false; }

        // find the "fmt " and "data" chunks
        int pos = 12, dataPos = -1, dataLen = 0, rate = 0;
        short format = 0, channels = 0, bits = 0;
        while (pos + 8 <= b.Length)
        {
            string id = Encoding.ASCII.GetString(b, pos, 4);
            int len = BitConverter.ToInt32(b, pos + 4);
            if (id == "fmt ")
            {
                format = BitConverter.ToInt16(b, pos + 8);
                channels = BitConverter.ToInt16(b, pos + 10);
                rate = BitConverter.ToInt32(b, pos + 12);
                bits = BitConverter.ToInt16(b, pos + 22);
                if (format == -2 && len >= 26) format = BitConverter.ToInt16(b, pos + 8 + 24);   // "extensible" WAV
            }
            else if (id == "data")
            {
                dataPos = pos + 8;
                dataLen = Math.Min(len, b.Length - dataPos);
                break;
            }
            if (len < 0) break;
            pos += 8 + len + (len & 1);
        }

        bool ok = (format == 1 && (bits == 16 || bits == 24 || bits == 32)) || (format == 3 && bits == 32);
        if (dataPos < 0 || channels <= 0 || rate <= 0 || !ok)
        { info = $"unsupported WAV (format {format}, {bits} bit), skipped"; return false; }

        int bytesPer = bits / 8, frameBytes = bytesPer * channels, frames = dataLen / frameBytes;
        float thr = Mathf.Pow(10f, ThresholdDb / 20f);
        int win = Mathf.Max(1, rate / 100);                 // 10 ms windows

        int first = -1, last = -1;
        for (int w = 0; w * win < frames; w++)
        {
            double sum = 0; int count = 0;
            int end = Math.Min(frames, (w + 1) * win);
            for (int fr = w * win; fr < end; fr++)
                for (int c = 0; c < channels; c++)
                {
                    float v = Read(b, dataPos + fr * frameBytes + c * bytesPer, format, bits);
                    sum += v * v; count++;
                }
            if (count > 0 && Math.Sqrt(sum / count) > thr)
            {
                if (first < 0) first = w;
                last = w;
            }
        }
        if (first < 0) { info = "completely silent, skipped"; return false; }

        int start = Math.Max(0, first * win - (int)(LeadPad * rate));
        int stop = Math.Min(frames, (last + 1) * win + (int)(TailPad * rate));
        cutSeconds = (double)(frames - (stop - start)) / rate;
        if (cutSeconds < 0.05) { info = "already trimmed"; return false; }

        // back up the original
        string backup = Path.Combine(backupRoot, path);
        Directory.CreateDirectory(Path.GetDirectoryName(backup));
        File.Copy(path, backup, true);

        // write the trimmed file (same sound format)
        int newLen = (stop - start) * frameBytes;
        using (var ms = new MemoryStream())
        using (var w = new BinaryWriter(ms))
        {
            w.Write(Encoding.ASCII.GetBytes("RIFF"));
            w.Write(36 + newLen);
            w.Write(Encoding.ASCII.GetBytes("WAVE"));
            w.Write(Encoding.ASCII.GetBytes("fmt "));
            w.Write(16);
            w.Write(format);
            w.Write(channels);
            w.Write(rate);
            w.Write(rate * frameBytes);
            w.Write((short)frameBytes);
            w.Write(bits);
            w.Write(Encoding.ASCII.GetBytes("data"));
            w.Write(newLen);
            w.Write(b, dataPos + start * frameBytes, newLen);
            File.WriteAllBytes(path, ms.ToArray());
        }

        info = $"cut {cutSeconds:0.00} s (start {start / (float)rate:0.00} s, end {(frames - stop) / (float)rate:0.00} s)";
        return true;
    }

    static float Read(byte[] b, int o, short format, short bits)
    {
        if (format == 3) return BitConverter.ToSingle(b, o);
        switch (bits)
        {
            case 16: return BitConverter.ToInt16(b, o) / 32768f;
            case 24: return (b[o] | (b[o + 1] << 8) | ((sbyte)b[o + 2] << 16)) / 8388608f;
            default: return BitConverter.ToInt32(b, o) / 2147483648f;
        }
    }

    static string SelectedFolder()
    {
        foreach (UnityEngine.Object o in Selection.GetFiltered<UnityEngine.Object>(SelectionMode.Assets))
        {
            string p = AssetDatabase.GetAssetPath(o);
            if (AssetDatabase.IsValidFolder(p)) return p;
        }
        return null;
    }
}
