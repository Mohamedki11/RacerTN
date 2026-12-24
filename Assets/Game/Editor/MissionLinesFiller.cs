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
    // ------------------------------------------------------------------ the script (English subtitles): Missions 1, 2 and 3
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
        { "M2_01", new L("Chokri", "Hello Skander, good morning, champion! I've got a good job for you today, not like the usual ones.") },
        { "M2_02", new L("Skander", "Morning. And the three hundred from last time?") },
        { "M2_03", new L("Chokri", "Oh, come on! Today I'll make it up to you, and more. Listen: two thousand dinars for three deliveries, seven hundred up front.") },
        { "M2_04", new L("Skander", "I take the seven hundred in my hand before I move, Chokri.") },
        { "M2_05", new L("Chokri", "Of course, my friend, relax! The man at the garage has your money. Take it before you lift a single box.") },
        { "M2_06", new L("Skander", "Strange... You never pay up front.") },
        { "M2_07", new L("Chokri", "Son, business is good, and my trust in you has grown! Stop overthinking and go to the garage. The man is waiting for you.") },
        { "M2_08", new L("Skander", "Fine. I'm on my way.") },
        { "M2_09", new L("Man", "Two boxes in the car. Come on, go, quickly!") },
        { "M2_10", new L("Skander", "And the seven hundred?") },
        { "M2_11", new L("Man", "Yes, here... Chokri says you're careful. Take it, and go before somebody sees us.") },
        { "M2_12", new L("Skander", "I'll count it here first.") },
        { "M2_13", new L("Man", "It's all there, brother, I swear! Please, move the car!") },
        { "M2_14", new L("Skander", "...Cop behind me.") },
        { "M2_15", new L("Chokri", "A cop behind you? Here's your moment, lose him... That's why I pay you!") },
        { "M2_16", new L("Skander", "Let me drive.") },
        { "M2_17", new L("Chokri", "Well done, boss! The second one went clean, the goods arrived.") },
        { "M2_18", new L("Skander", "Fine. And the third one, where?") },
        { "M2_19", new L("Chokri", "I'm coming to it, don't rush... The buyers asked for Skander by name! The whole port is talking about you today.") },
        { "M2_20", new L("Skander", "Don't say my name on the phone.") },
        { "M2_21", new L("Chokri", "Why so scared? The name is what brings the money! Listen, I just sent you the third drop.") },
        { "M2_22", new L("Skander", "I told you I don't want my name going around. Just send me the place.") },
        { "M2_23", new L("Chokri", "Yes sir, yes... get ready.") },
        { "M2_24", new L("Chokri", "Listen, take the old dirt track behind the cemetery. No checkpoints there, but it's full of holes.") },
        { "M2_25", new L("Skander", "The car's going to fall apart... Where are you sending me?") },
        { "M2_26", new L("Chokri", "Hold the wheel tight and push on. The hideout is at the end of the track.") },
        { "M2_27", new L("Skander", "Three police cars behind me...?") },
        { "M2_28", new L("Chokri", "This is Chokri. I can't pick up now, leave me a message.") },
        { "M2_29", new L("Skander", "He's not picking up... Fine, Chokri, fine.") },
        { "M2_30", new L("Skander", "The house is just ahead... I have to get there before them.") },
        { "M2_31", new L("Walid", "Skander...? There is no power but with God. You?") },
        { "M2_32", new L("Skander", "Uncle Walid... keep your voice down.") },
        { "M2_33", new L("Walid", "Afraid of a scandal now? The street is blocked at both ends. What are you carrying in the car?") },
        { "M2_34", new L("Skander", "I don't know. I only deliver.") },
        { "M2_35", new L("Walid", "You only deliver... I know your father, Si Abdelaziz, from the clinic, Skander. And I know why you do this.") },
        { "M2_36", new L("Skander", "If you know, let me go, Uncle Walid.") },
        { "M2_37", new L("Walid", "Go where? One day you'll end up in prison, and who will stand by your father then?") },
        { "M2_38", new L("Skander", "I have no other way.") },
        { "M2_39", new L("Walid", "This road leads to prison, it won't pay for a clinic. And everyone is starting to say your name, son... We were waiting for you.") },
        { "M2_40", new L("Skander", "...So you've been waiting for me for a while?") },
        { "M2_41", new L("Walid", "That doesn't matter now. Open the trunk. The boxes stay here.") },
        { "M2_42", new L("Skander", "And the men with you?") },
        { "M2_43", new L("Walid", "This time I'll cover for you... This time only, Skander.") },
        { "M2_44", new L("Walid", "Go now, and don't let me find you on this street again. Say hello to Si Abdelaziz for me.") },
        { "M2_45", new L("Chokri", "What did you do?! How did you lose the goods?! Do you know how much it was worth?!") },
        { "M2_46", new L("Skander", "The cops were already there before I arrived.") },
        { "M2_47", new L("Chokri", "I don't care! Two thousand dinars gone in the air, how do I pay people now?!") },
        { "M2_48", new L("Skander", "The seven hundred are already in my pocket.") },
        { "M2_49", new L("Skander", "And you... didn't even ask if something happened to me.") },

        // ---- Mission 3 ----
        { "M3_01", new L("Kouki", "Morning, boss! Is my car still running, or did you put it into a wall? How's your dad doing today?") },
        { "M3_02", new L("Skander", "...Huh? He's alright. Heading to the clinic now.") },
        { "M3_03", new L("Kouki", "Why are you spaced out this morning? Go check on him and let me know... and go easy on my car!") },
        { "M3_04", new L("Eya", "Good morning. Si Abdelaziz is awake, just don't stay too long.") },
        { "M3_05", new L("Skander", "...Morning.") },
        { "M3_06", new L("Si Abdelaziz", "Skander...? Come in, son, come in.") },
        { "M3_07", new L("Skander", "How are you today, Dad?") },
        { "M3_08", new L("Si Abdelaziz", "Alright, thank God... Eya here takes good care of me.") },
        { "M3_09", new L("Eya", "Just doing my job, Si Abdelaziz. Take your time, I'm still finishing up here.") },
        { "M3_10", new L("Si Abdelaziz", "Skander... what's that smell of petrol on your clothes?") },
        { "M3_11", new L("Skander", "...Work, Dad. Helping Kouki at the garage.") },
        { "M3_12", new L("Si Abdelaziz", "You smell of petrol and lies, my son. Like your uncle.") },
        { "M3_13", new L("Skander", "I'm not like him, Dad.") },
        { "M3_14", new L("Si Abdelaziz", "I hope so, son... I hope so. Tell me, did you sleep alright last night?") },
        { "M3_15", new L("Skander", "Yeah, I slept. You take care of yourself.") },
        { "M3_16", new L("Si Abdelaziz", "Don't worry about me... and eat on time, you look worn out.") },
        { "M3_17", new L("Skander", "Okay, Dad. I'll come back this evening.") },
        { "M3_18", new L("Eya", "Wait a second.") },
        { "M3_19", new L("Skander", "...Is something wrong?") },
        { "M3_20", new L("Eya", "You're the driver from that night.") },
        { "M3_21", new L("Skander", "And you're the nurse who tells people to drive slowly.") },
        { "M3_22", new L("Eya", "I didn't ask you then, and I'm not going to ask you today. But your father... he asks for you all the time.") },
        { "M3_23", new L("Skander", "I know. I come to see him every day.") },
        { "M3_24", new L("Eya", "This treatment won't wait, Skander. It has to start as soon as possible.") },
        { "M3_25", new L("Skander", "I know. Thank you, Eya.") },
        { "M3_26", new L("Chokri", "Hey Skander, brother! How are you today? I've got an easy midday run for you. Six hundred dinars, simple.") },
        { "M3_27", new L("Skander", "Money before the job.") },
        { "M3_28", new L("Chokri", "Haha, always cash-first, my friend! Alright, three hundred now and three hundred on arrival, good?") },
        { "M3_29", new L("Skander", "No. All six hundred before I start the car.") },
        { "M3_30", new L("Chokri", "...Alright, just for you. The guy at the spot has it. I'll send you the address.") },
        { "M3_31", new L("Kouki", "Hey Skander... where are you right now?") },
        { "M3_32", new L("Skander", "On the road. What's wrong, you sound tired?") },
        { "M3_33", new L("Kouki", "Came to open the garage this morning... found everything smashed, nothing left standing.") },
        { "M3_34", new L("Skander", "...Did they steal anything?") },
        { "M3_35", new L("Kouki", "Didn't take a thing. They broke everything, only left the coffee machine... Professionals.") },
        { "M3_36", new L("Skander", "This is all because of me... I'm coming over now.") },
        { "M3_37", new L("Kouki", "Forget it. What matters is that my car's safe with you. The garage can be fixed.") },
        { "M3_38", new L("Skander", "...I can't leave you alone like this.") },
        { "M3_39", new L("Kouki", "Work, Skander. Your father needs the money.") },
        { "M3_40", new L("Chokri", "Skander, my friend! Tonight there's a big job. Fifteen hundred dinars. Ready?") },
        { "M3_41", new L("Skander", "Who knows my name, other than you?") },
        { "M3_42", new L("Chokri", "No, nobody brother, nobody! Anyway, the goods are waiting and the money's ready. When do you roll out?") },
        { "M3_43", new L("Skander", "...Send the spot.") },
        { "M3_44", new L("Kouki", "...Keep driving, Skander. Don't stop here.") },
        { "M3_45", new L("Skander", "I'm sorry, Kouki. I got the money... but this is my fault.") },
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
        var d = g.GetComponent<MissionEvent>(); if (d != null) return d;
        return null;
    }

    void OnGUI()
    {
        EditorGUILayout.HelpBox("1. Drag a leg (MissionStop), a Cutscene, an Event (MissionEvent) or a mission (MissionPickup) below\n" +
                                "2. Pick which list to fill\n" +
                                "3. Type the lines, e.g. M1_13-M1_20  or  M2_09-M2_13  or  M1_21, M1_23, M1_25\n" +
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
        report = missing.Count == 0 ? "Every line has a voice file."
                                    : "Missing voice files in " + voiceFolder + ":\n" + string.Join("\n", missing);
    }
}
