using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// RacerTN > Phone Calls
/// Puts a ringing (or dialing) sound before every phone call of the three missions and a hang-up sound after it, wherever
/// the lines are now (stops, events, cutscenes). It also adds the calls after the bust in Mission 2: Chokri (M2_45 to M2_49),
/// then the unknown number ("Stop") if there is a voice for it.
/// You can press the button again any time (after a refill, or to change the ringtone): nothing is added twice.
/// </summary>
public class PhoneCalls : EditorWindow
{
    enum Start { Ring, Dial }

    struct Call
    {
        public string first, last; public Start start;
        public Call(string f, string l, Start s) { first = f; last = l; start = s; }
    }

    // first line of the call, last line, and who calls (Ring = someone calls Skander, Dial = Skander calls)
    static readonly Call[] Calls =
    {
        new Call("M1_01", "M1_03", Start.Ring), new Call("M1_05", "M1_10", Start.Dial), new Call("M1_13", "M1_20", Start.Ring), new Call("M1_21", "M1_27", Start.Ring),
        new Call("M2_01", "M2_08", Start.Ring), new Call("M2_15", "M2_16", Start.Ring), new Call("M2_17", "M2_23", Start.Ring), new Call("M2_24", "M2_26", Start.Ring),
        new Call("M2_28", "M2_28", Start.Dial), new Call("M2_45", "M2_49", Start.Ring),
        new Call("M3_01", "M3_03", Start.Ring), new Call("M3_26", "M3_30", Start.Ring), new Call("M3_31", "M3_39", Start.Ring), new Call("M3_40", "M3_43", Start.Ring),
    };

    static readonly string[,] AfterBust =
    {
        { "M2_45", "Chokri", "What did you do?! How did you lose the goods?! Do you know how much it was worth?!" },
        { "M2_46", "Skander", "The cops were already there before I arrived." },
        { "M2_47", "Chokri", "I don't care! Two thousand dinars gone in the air, how do I pay people now?!" },
        { "M2_48", "Skander", "The seven hundred are already in my pocket." },
        { "M2_49", "Skander", "And you... didn't even ask if something happened to me." },
    };

    AudioClip ring, dial, hangUp, silence, stopVoice;
    string report = "";
    Vector2 scroll;

    [MenuItem("RacerTN/Phone Calls")]
    static void Open()
    {
        var w = GetWindow<PhoneCalls>("Phone Calls");
        w.minSize = new Vector2(420, 420);
        w.ring = w.ring ?? Clip("phone ring and pick up");
        w.dial = w.dial ?? Clip("phone number + dial");
        w.hangUp = w.hangUp ?? Clip("cell-phone-hang-up-100514");
        w.silence = w.silence ?? Clip("Silence_3s");
        w.stopVoice = w.stopVoice ?? Clip("M2_50") ?? Clip("M2_STOP");
    }

    static AudioClip Clip(string name)
    {
        foreach (var guid in AssetDatabase.FindAssets("t:AudioClip"))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            if (string.Equals(Path.GetFileNameWithoutExtension(p), name, StringComparison.OrdinalIgnoreCase)) return AssetDatabase.LoadAssetAtPath<AudioClip>(p);
        }
        return null;
    }

    void OnGUI()
    {
        EditorGUILayout.LabelField("Sounds", EditorStyles.boldLabel);
        ring = Slot("Someone calls Skander", ring);
        dial = Slot("Skander calls", dial);
        hangUp = Slot("Hang up", hangUp);
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("The unknown number (can be empty for now)", EditorStyles.boldLabel);
        stopVoice = Slot("Voice: \"Stop\"", stopVoice);
        silence = Slot("Silence before it", silence);
        EditorGUILayout.Space();
        GUI.enabled = !Application.isPlaying && ring != null && dial != null && hangUp != null;
        if (GUILayout.Button("Add the phone sounds to all calls", GUILayout.Height(34))) Run();
        GUI.enabled = true;
        scroll = EditorGUILayout.BeginScrollView(scroll);
        if (report.Length > 0) EditorGUILayout.HelpBox(report, MessageType.None);
        EditorGUILayout.EndScrollView();
    }

    static AudioClip Slot(string label, AudioClip c) { return (AudioClip)EditorGUILayout.ObjectField(label, c, typeof(AudioClip), false); }

    // One list of lines somewhere in the scene
    class Lines
    {
        public Object owner; public string name; public Func<MissionLine[]> get; public Action<MissionLine[]> set;
    }

    static List<Lines> AllLists()
    {
        var res = new List<Lines>();
        foreach (var s in All<MissionStop>())
        {
            var x = s;
            res.Add(new Lines { owner = x, name = x.name + " / Lines On Start", get = () => x.linesOnStart, set = v => x.linesOnStart = v });
            res.Add(new Lines { owner = x, name = x.name + " / On Arrive", get = () => x.onArrive, set = v => x.onArrive = v });
        }
        foreach (var e in All<MissionEvent>()) { var x = e; res.Add(new Lines { owner = x, name = x.name, get = () => x.lines, set = v => x.lines = v }); }
        foreach (var c in All<Cutscene>()) { var x = c; res.Add(new Lines { owner = x, name = x.name + " (cutscene)", get = () => x.lines, set = v => x.lines = v }); }
        foreach (var s in All<StoryMission>()) { var x = s; res.Add(new Lines { owner = x, name = x.name + " / After Bust Lines", get = () => x.afterBustLines, set = v => x.afterBustLines = v }); }
        return res;
    }

    static T[] All<T>() where T : Object { return Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None); }

    void Run()
    {
        report = "";
        AddAfterBust();
        var lists = AllLists();
        int done = 0;
        foreach (var call in Calls)
        {
            bool found = false;
            foreach (var l in lists)
            {
                var arr = l.get();
                if (arr == null) continue;
                var list = arr.ToList();
                int a = IndexOf(list, call.first), b = IndexOf(list, call.last);
                if (a < 0 || b < a) continue;
                found = true;

                Undo.RecordObject(l.owner, "Phone sounds");
                if (b + 1 < list.Count && IsPhoneSound(list[b + 1])) list[b + 1].voice = hangUp;
                else list.Insert(b + 1, Sound(hangUp));
                AudioClip first = call.start == Start.Ring ? ring : dial;
                if (a > 0 && IsPhoneSound(list[a - 1]) && list[a - 1].voice != hangUp) list[a - 1].voice = first;
                else list.Insert(a, Sound(first));
                l.set(list.ToArray());
                EditorUtility.SetDirty(l.owner);
                report += "ok  " + call.first + " to " + call.last + ":  " + l.name + "\n";
                done++;
            }
            if (!found) report += "--  " + call.first + " to " + call.last + ": not in the scene\n";
        }
        report = done + " calls have their sounds.\n\n" + report;
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
    }

    // Mission 2, over the result screen: Chokri shouts, then (if there is a voice) the unknown number
    void AddAfterBust()
    {
        StoryMission target = null;
        foreach (var s in All<StoryMission>())
        {
            var p = s.GetComponent<MissionPickup>();
            if (p != null && p.storyOrder == 2) target = s;
        }
        if (target == null) { report += "!!  Mission_2 has no Story Mission component: Chokri's call after the bust was not added\n"; return; }

        var list = new List<MissionLine>();
        for (int i = 0; i < AfterBust.GetLength(0); i++)
        {
            var v = Clip(AfterBust[i, 0]);
            if (v == null) report += "!!  voice " + AfterBust[i, 0] + " not found\n";
            list.Add(new MissionLine { speaker = AfterBust[i, 1], text = AfterBust[i, 2], voice = v });
        }
        if (stopVoice != null)
        {
            list.Add(Sound(hangUp));
            if (silence != null) list.Add(Sound(silence));
            list.Add(Sound(ring));
            if (silence != null) list.Add(Sound(silence));
            list.Add(new MissionLine { speaker = "Unknown number", text = "Stop.", voice = stopVoice });    // no hang-up sound after it, on purpose
        }
        Undo.RecordObject(target, "Calls after the bust");
        target.afterBustLines = list.ToArray();
        EditorUtility.SetDirty(target);
        report += "ok  Mission 2 after the bust: Chokri" + (stopVoice != null ? " + the \"Stop\" call" : " (no \"Stop\" voice yet)") + "\n";
    }

    static int IndexOf(List<MissionLine> list, string clip)
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i] != null && list[i].voice != null && string.Equals(list[i].voice.name, clip, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    bool IsPhoneSound(MissionLine l)
    {
        if (l == null || l.voice == null) return false;
        return l.voice == ring || l.voice == dial || l.voice == hangUp || l.voice.name.ToLower().Contains("phone");
    }

    static MissionLine Sound(AudioClip c) { return new MissionLine { speaker = "", text = "", voice = c }; }
}
