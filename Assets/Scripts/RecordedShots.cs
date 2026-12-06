using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Camera views recorded in Play mode with the ShotRecorder (keys 1 and 2).
/// It lives in Assets/Resources/RecordedShots.asset. Assets keep their changes after Play mode ends,
/// so the recorded views survive; a Cutscene's "Add recorded shots" button turns them into shots.
/// </summary>
public class RecordedShots : ScriptableObject
{
    [System.Serializable]
    public class Pose
    {
        public Vector3 position;
        public Quaternion rotation;
        public bool hasGlide;           // 2 was pressed: the camera glides to the second pose
        public Vector3 glidePosition;
        public Quaternion glideRotation;
    }

    public List<Pose> poses = new List<Pose>();
}
