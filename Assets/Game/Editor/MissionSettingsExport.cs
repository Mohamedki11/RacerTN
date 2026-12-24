using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// RacerTN > Copy Mission Settings
/// Writes every setting of every story mission (mission, stops, events, cutscenes) into Mission_Settings.txt in the
/// project folder, and shows the file. It only reads: nothing in the scene is changed.
/// </summary>
public static class MissionSettingsExport
{
    [MenuItem("RacerTN/Copy Mission Settings")]
    static void Export()
    {
        var sb = new StringBuilder("RacerTN mission settings. A field that is not written = 0, empty or unticked.\n");
        var missions = Object.FindObjectsByType<MissionPickup>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .OrderBy(m => m.storyOrder).ThenBy(m => m.name).ToArray();

        foreach (var m in missions)
        {
            sb.Append("\n\n################ ").Append(m.name).Append(m.gameObject.activeInHierarchy ? "" : " (off)").Append('\n');
            foreach (var b in m.GetComponents<MonoBehaviour>()) Write(sb, b, "");
            foreach (var b in m.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (b == null || b.gameObject == m.gameObject) continue;
                if (b is MissionStop || b is MissionEvent) Write(sb, b, "  ");
            }
        }

        sb.Append("\n\n################ Cutscenes\n");
        foreach (var c in Object.FindObjectsByType<Cutscene>(FindObjectsInactive.Include, FindObjectsSortMode.None).OrderBy(c => c.name)) Write(sb, c, "");

        sb.Append("\n\n################ Managers\n");
        foreach (var x in Object.FindObjectsByType<MissionManager>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Write(sb, x, "");
        foreach (var x in Object.FindObjectsByType<PoliceDirector>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Write(sb, x, "");

        string path = Path.GetFullPath("Mission_Settings.txt");
        File.WriteAllText(path, sb.ToString());
        EditorGUIUtility.systemCopyBuffer = sb.ToString();
        EditorUtility.RevealInFinder(path);
        Debug.Log("Mission settings of " + missions.Length + " missions saved in " + path + " (and copied).");
    }

    static void Write(StringBuilder sb, MonoBehaviour b, string indent)
    {
        if (b == null) return;                                  // a missing script
        Vector3 p = b.transform.position;
        sb.Append('\n').Append(indent).Append("== ").Append(b.name).Append(" [").Append(b.GetType().Name).Append("] at ")
          .Append(Mathf.RoundToInt(p.x)).Append(", ").Append(Mathf.RoundToInt(p.y)).Append(", ").Append(Mathf.RoundToInt(p.z))
          .Append(b.gameObject.activeInHierarchy ? "" : " (off)").Append('\n');

        var it = new SerializedObject(b).GetIterator();
        bool enter = true;
        while (it.NextVisible(enter))
        {
            enter = it.propertyType == SerializedPropertyType.Generic;
            if (enter || it.propertyPath == "m_Script") continue;
            string v = Value(it);
            if (v.Length > 0) sb.Append(indent).Append("   ").Append(it.propertyPath.Replace(".Array.data", "")).Append(" = ").Append(v).Append('\n');
        }
    }

    static string Value(SerializedProperty p)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        switch (p.propertyType)
        {
            case SerializedPropertyType.Integer: return p.intValue == 0 ? "" : p.intValue.ToString();
            case SerializedPropertyType.Float: return p.floatValue == 0f ? "" : p.floatValue.ToString("0.###", inv);
            case SerializedPropertyType.Boolean: return p.boolValue ? "yes" : "";
            case SerializedPropertyType.String: return p.stringValue.Replace("\n", " ");
            case SerializedPropertyType.ObjectReference: return p.objectReferenceValue == null ? "" : p.objectReferenceValue.name;
            case SerializedPropertyType.Enum:
                int i = p.enumValueIndex;
                return i >= 0 && i < p.enumDisplayNames.Length ? p.enumDisplayNames[i] : "";
            default: return "";
        }
    }
}
