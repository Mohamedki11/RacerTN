using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// RacerTN > Mission Lines Filler
/// Fills any list of mission lines (a MissionStop's "Lines On Start" / "On Arrive", a Cutscene's "Lines",
/// a MissionPickup's "On Success"...) from a range of line numbers like "M1_13-M1_20":
/// speaker, English subtitle and the voice clip (found by file name in the voice folder).
/// A combined recording named like "M1_37+38" is used for both lines (one entry, both texts).
/// Everything is undoable (Ctrl+Z).
/// </summary>
public class MissionLinesFiller : EditorWindow
{
    // ------------------------------------------------------------------ the script (English subtitles)
    struct L { public string who, text; public L(string w, string t) { who = w; text = t; } }

    static readonly Dictionary<string, L> Script = new Dictionary<string, L>
    {
        { "M1_01", new L("Clinic", "Hello, this is the clinic. A message for Mr. Skander, about your father, Mr. Abdelaziz.") },
        { "M1_02", new L("Clinic", "The doctor saw the results and confirmed the treatment. It must start within two months at most.") },
        { "M1_03", new L("Clinic", "The deposit is thirty thousand dinars. Call us back when you can. May God heal him.") },
        { "M1_04", new L("Skander", "Thirty thousand...") },
        { "M1_05", new L("Chokri", "Skander! I knew you'd call. Everyone calls Chokri in the end.") },
        { "M1_06", new L("Skander", "I need work.") },
        { "M1_07", new L("Chokri", "Work? Just like that, no hello? ...Fine, fine, I get it.") },
        { "M1_08", new L("Chokri", "I've got a little thing. A box. Pick it up, drop it off, don't open it, don't ask. Easy money.") },
        { "M1_09", new L("Skander", "How much?") },
        { "M1_10", new L("Chokri", "Enough. I'll send you the place now.") },
        { "M1_11", new L("Chokri", "Don't talk to the guy, he doesn't like talking. Like you. You'll get along.") },
        { "M1_12", new L("Chokri", "Now drive like a grandma. Nobody stops a grandma.") },
        { "M1_13", new L("Kouki", "Skander. Where's my car?") },
        { "M1_14", new L("Skander", "Our car.") },
        { "M1_15", new L("Kouki", "My car. I fixed that engine with these hands. You fixed nothing. Just the radio.") },
        { "M1_16", new L("Kouki", "If I find one scratch on it, I'll sell your kidney. ...No, keep your kidney. Your father might need it.") },
        { "M1_17", new L("Skander", "Kouki.") },
        { "M1_18", new L("Kouki", "Okay, okay. How is he?") },
        { "M1_19", new L("Skander", "Not good.") },
        { "M1_20", new L("Kouki", "...Bring the car back. And bring yourself back too.") },
        { "M1_21", new L("Chokri", "Delivered? Well done. See? Easy.") },
        { "M1_22", new L("Skander", "The money.") },
        { "M1_23", new L("Chokri", "I'm sending you three hundred now.") },
        { "M1_24", new L("Skander", "You said five hundred.") },
        { "M1_25", new L("Chokri", "I said 'enough'. Trust is built, my friend. Like a house.") },
        { "M1_26", new L("Skander", "Next time, five hundred.") },
        { "M1_27", new L("Chokri", "Next time, we'll see. Ciao, champion.") },
        { "M1_28", new L("Man", "Come on, who's driving you home, kitten?") },
        { "M1_29", new L("Eya", "I said no. I'm waiting for someone.") },
        { "M1_30", new L("Skander", "You okay?") },
        { "M1_31", new L("Eya", "I'm fine. Thanks.") },
        { "M1_32", new L("Skander", "Your car?") },
        { "M1_33", new L("Eya", "It broke down. I'll call a taxi.") },
        { "M1_34", new L("Skander", "Want a ride?") },
        { "M1_35", new L("Eya", "No, thanks. The taxi's coming.") },
        { "M1_36", new L("Eya", "Not even one taxi...") },
        { "M1_37", new L("Eya", "...Fine. But don't get any ideas.") },
        { "M1_38", new L("Eya", "I'm sending your plate number to my friend.") },
        { "M1_39", new L("Skander", "Fair enough.") },
        { "M1_40", new L("Eya", "You drive like someone who did something bad today.") },
        { "M1_41", new L("Skander", "Long day.") },
        { "M1_42", new L("Eya", "Me too. Twelve hours at work. Then the car. Then those guys.") },
        { "M1_43", new L("Eya", "You can put some music on. You don't have to talk.") },
        { "M1_44", new L("Skander", "I wasn't going to.") },
        { "M1_45", new L("Eya", "(laughs softly)") },
        { "M1_46", new L("Eya", "Here. Thank you, really.") },
        { "M1_47", new L("Eya", "And drive slowly. People like you end up in my hospital.") },
        { "M1_48", new L("Si Abdelaziz", "Skander, my son. Where are you? You said you'd come today.") },
        { "M1_49", new L("Si Abdelaziz", "The food here is awful. Bring me bread from Uncle Salah's. And come. That's all.") },
    };

    // ------------------------------------------------------------------ window
    Component target;
    int listIndex;
    string range = "M1_13-M1_20";
    bool replace = true;
    string voiceFolder = "Assets/Audio/Voices";
    Vector2 scroll;
    string report = "";

    [MenuItem("RacerTN/Mission Lines Filler")]
    static void Open()
    {
        var w = GetWindow<MissionLinesFiller>("Mission Lines");
        w.minSize = new Vector2(420, 420);
        if (Selection.activeGameObject != null) w.target = LinesHolder(Selection.activeGameObject);
    }

    // the component on this object that has mission lines (Unity's 'null' components don't work with ??)
    static Component LinesHolder(GameObject g)
    {
        if (g == null) return null;
        var a = g.GetComponent<MissionStop>(); if (a != null) return a;
        var b = g.GetComponent<Cutscene>(); if (b != null) return b;
        var c = g.GetComponent<MissionPickup>(); if (c != null) return c;
        return null;
    }

    void OnGUI()
    {
        EditorGUILayout.HelpBox("1. Drag a leg (MissionStop), a Cutscene or a mission (MissionPickup) below\n" +
                                "2. Pick which list to fill\n" +
                                "3. Type the lines, e.g. M1_13-M1_20  or  M1_21, M1_23, M1_25\n" +
                                "4. Press Fill", MessageType.Info);

        target = (Component)EditorGUILayout.ObjectField("Leg / Cutscene / Mission", target, typeof(Component), true);
        if (target is Transform t)
        {
            var holder = LinesHolder(t.gameObject);
            if (holder != null) target = holder;
        }

        var lists = target != null ? LineLists(target) : new List<(string path, string label)>();
        if (target != null && lists.Count == 0)
            EditorGUILayout.HelpBox("This object has no list of mission lines. Drag the object that has MissionStop, Cutscene or MissionPickup.", MessageType.Warning);
        if (lists.Count > 0)
        {
            listIndex = Mathf.Clamp(listIndex, 0, lists.Count - 1);
            listIndex = EditorGUILayout.Popup("List to fill", listIndex, lists.Select(l => l.label).ToArray());
        }

        range = EditorGUILayout.TextField("Lines", range);
        replace = EditorGUILayout.ToggleLeft("Replace what is in the list now (untick to add at the end)", replace);
        voiceFolder = EditorGUILayout.TextField("Voice folder", voiceFolder);

        EditorGUILayout.Space();
        GUI.enabled = lists.Count > 0;
        if (GUILayout.Button("Fill", GUILayout.Height(30))) Fill(lists[listIndex].path);
        GUI.enabled = true;
        if (GUILayout.Button("Fix voice import settings (mono, small, fast)")) FixImports();
        if (GUILayout.Button("Check: which voice files are missing?")) CheckMissing();

        if (!string.IsNullOrEmpty(report))
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.HelpBox(report, MessageType.None);
            EditorGUILayout.EndScrollView();
        }
    }

    // every MissionLine[] list on the component
    static List<(string path, string label)> LineLists(Component c)
    {
        var res = new List<(string, string)>();
        var so = new SerializedObject(c);
        var it = so.GetIterator();
        bool enter = true;
        while (it.NextVisible(enter))
        {
            enter = false;
            if (it.isArray && it.propertyType == SerializedPropertyType.Generic && it.arrayElementType == "MissionLine")
                res.Add((it.propertyPath, it.displayName));
        }
        return res;
    }

    // "M1_13-M1_20", "M1_13-20", "M1_21, M1_23"
    static List<string> ParseRange(string s)
    {
        var ids = new List<string>();
        foreach (var part0 in s.Split(','))
        {
            string part = part0.Trim().ToUpper().Replace(" ", "");
            if (part.Length == 0) continue;
            var ends = part.Split('-');
            if (ends.Length == 2)
            {
                string prefix = ends[0].Contains("_") ? ends[0].Substring(0, ends[0].LastIndexOf('_') + 1) : "M1_";
                if (int.TryParse(ends[0].Substring(ends[0].LastIndexOf('_') + 1), out int a) &&
                    int.TryParse(ends[1].Substring(ends[1].LastIndexOf('_') + 1), out int b))
                    for (int i = a; i <= b; i++) ids.Add(prefix + i.ToString("00"));
            }
            else ids.Add(part.Contains("_") ? part : "M1_" + part);
        }
        return ids;
    }

    Dictionary<string, AudioClip> FindClips()
    {
        var map = new Dictionary<string, AudioClip>();
        if (!AssetDatabase.IsValidFolder(voiceFolder)) return map;
        foreach (var guid in AssetDatabase.FindAssets("t:AudioClip", new[] { voiceFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clip != null) map[System.IO.Path.GetFileNameWithoutExtension(path).ToUpper()] = clip;
        }
        return map;
    }

    // a combined recording that holds this line, e.g. "M1_37+38"
    static string CombinedKey(Dictionary<string, AudioClip> clips, string id)
    {
        string prefix = id.Substring(0, id.LastIndexOf('_') + 1);
        int n = int.Parse(id.Substring(id.LastIndexOf('_') + 1));
        foreach (var k in clips.Keys)
        {
            if (!k.Contains("+") || !k.StartsWith(prefix)) continue;
            var nums = k.Substring(prefix.Length).Split('+');
            if (nums.Any(x => int.TryParse(x, out int v) && v == n)) return k;
        }
        return null;
    }

    void Fill(string listPath)
    {
        var ids = ParseRange(range);
        if (ids.Count == 0) { report = "Type some lines, e.g. M1_13-M1_20"; return; }
        if (!AssetDatabase.IsValidFolder(voiceFolder)) { report = "The voice folder doesn't exist: " + voiceFolder; return; }
        var clips = FindClips();

        var so = new SerializedObject(target);
        var list = so.FindProperty(listPath);
        Undo.RecordObject(target, "Fill mission lines");
        if (replace) list.ClearArray();

        var done = new HashSet<string>();
        var log = new List<string>();
        foreach (var id in ids)
        {
            if (done.Contains(id)) continue;
            if (!Script.TryGetValue(id, out var line)) { log.Add("??  " + id + ": not in the script, skipped"); continue; }

            AudioClip clip;
            string text = line.text;
            string how;
            if (clips.TryGetValue(id, out clip)) how = "voice " + clip.name;
            else
            {
                string comb = CombinedKey(clips, id);
                if (comb != null)
                {
                    clip = clips[comb];
                    // one entry for the whole recording: join the texts of all its lines
                    string prefix = id.Substring(0, id.LastIndexOf('_') + 1);
                    var parts = comb.Substring(prefix.Length).Split('+')
                                    .Select(x => prefix + int.Parse(x).ToString("00")).ToList();
                    text = string.Join(" ", parts.Where(p => Script.ContainsKey(p)).Select(p => Script[p].text));
                    foreach (var p in parts) done.Add(p);
                    how = "voice " + clip.name + " (covers " + string.Join(" + ", parts) + ")";
                }
                else how = "NO VOICE FILE (subtitle only)";
            }
            done.Add(id);

            int i = list.arraySize;
            list.InsertArrayElementAtIndex(i);
            var e = list.GetArrayElementAtIndex(i);
            var sp = e.FindPropertyRelative("speaker");
            var tx = e.FindPropertyRelative("text");
            var vo = e.FindPropertyRelative("voice");
            if (sp == null || tx == null || vo == null)
            {
                report = "MissionLine doesn't have the fields speaker / text / voice. Send MissionLine.cs to Claude.";
                return;
            }
            sp.stringValue = line.who;
            tx.stringValue = text;
            vo.objectReferenceValue = clip;
            log.Add((clip != null ? "ok  " : "--  ") + id + "  " + line.who + ": " + how);
        }
        so.ApplyModifiedProperties();
        EditorUtility.SetDirty(target);
        report = "Filled " + target.name + "\n" + string.Join("\n", log);
    }

    void FixImports()
    {
        if (!AssetDatabase.IsValidFolder(voiceFolder)) { report = "The voice folder doesn't exist: " + voiceFolder; return; }
        int n = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:AudioClip", new[] { voiceFolder }))
        {
            var ai = AssetImporter.GetAtPath(AssetDatabase.GUIDToAssetPath(guid)) as AudioImporter;
            if (ai == null) continue;
            ai.forceToMono = true;
            ai.loadInBackground = true;
            var s = ai.defaultSampleSettings;
            s.loadType = AudioClipLoadType.CompressedInMemory;
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            s.quality = 0.6f;
            ai.defaultSampleSettings = s;
            ai.SaveAndReimport();
            n++;
        }
        report = "Import settings fixed on " + n + " voice files (mono, Vorbis, compressed in memory).";
    }

    void CheckMissing()
    {
        var clips = FindClips();
        var missing = new List<string>();
        foreach (var id in Script.Keys.OrderBy(k => k))
            if (!clips.ContainsKey(id) && CombinedKey(clips, id) == null) missing.Add(id + " (" + Script[id].who + ")");
        report = missing.Count == 0 ? "Every Mission 1 line has a voice file."
                                    : "Missing voice files in " + voiceFolder + ":\n" + string.Join("\n", missing);
    }
}
