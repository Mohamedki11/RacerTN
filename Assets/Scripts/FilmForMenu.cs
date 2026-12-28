#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.Media;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Films your car for the background of the main menu. It works only in the Unity editor and is never in the .exe.
///   Press Play in the map, then  RacerTN > Film For The Menu.  A small picture shows what the film camera sees.
///   C  next camera
///   V  you drive 20 seconds in SLOW MOTION, so it is easy to control. The tool remembers where the car and its wheels were.
/// Then it films ALONE: it plays your drive again, slowly, and calculates every picture in high quality. Don't touch anything.
/// The video is saved as Assets/Game/Resources/MenuVideo.mp4 and the menu plays it by itself.
/// You can delete this file when you have your video.
/// </summary>
[DefaultExecutionOrder(5000)]                    // after the car and the other cameras
public class FilmForMenu : MonoBehaviour
{
    const int Width = 1920, Height = 1080, Fps = 60, Seconds = 20, Mbit = 30;
    const float Slow = 0.35f;                    // speed of the game while you drive: 1 = normal, 0.35 = about 3 times slower
    const string Target = "Assets/Game/Resources/MenuVideo.mp4";

    // Where the camera is, seen from the car: x = right, y = up, z = forward (metres)
    static readonly Vector3[] Views = { new Vector3(-3.4f, 1.1f, 6.2f), new Vector3(-6.8f, 1.2f, 0.6f), new Vector3(-2.6f, 1.2f, -7f) };
    static readonly string[] Names = { "front", "side", "behind" };

    Camera cam;
    RenderTexture picture, small;                // drawn twice as big (4K), then made smaller: clean leaves and edges
    Texture2D frame;
    MediaEncoder encoder;
    Transform car;
    // The drive, one step for every step of the physics (50 per second)
    class Step { public Vector3 at; public Quaternion turned; public Vector3[] wheelAt; public Quaternion[] wheelTurned; }
    readonly List<Step> drive = new List<Step>();
    CarController.Wheel[] wheels;
    Rigidbody body;
    RigidbodyInterpolation smooth;
    bool driving;                                // now you drive, and it remembers
    Camera gameCam;
    int gameMask;

    LineRenderer[] lines = new LineRenderer[0];
    int view, frames;
    float yaw, sharpness;
    string message = "";
    string TempFile { get { return Path.Combine(Path.GetTempPath(), "RacerTN_MenuVideo.mp4"); } }

    [MenuItem("RacerTN/Film For The Menu")]
    static void Open()
    {
        if (!Application.isPlaying || PlayerCar.Find() == null || Camera.main == null)
        {
            EditorUtility.DisplayDialog("Film For The Menu", "Open the map, press Play, and wait until you can drive. Then click here again.", "OK");
            return;
        }
        if (Object.FindFirstObjectByType<FilmForMenu>() == null) new GameObject("Film For The Menu").AddComponent<FilmForMenu>();
    }

    void Start()
    {
        picture = new RenderTexture(Width * 2, Height * 2, 24);
        small = new RenderTexture(Width, Height, 0);
        frame = new Texture2D(Width, Height, TextureFormat.RGBA32, false);

        cam = new GameObject("Film Camera").AddComponent<Camera>();
        cam.transform.SetParent(transform);
        cam.CopyFrom(Camera.main);
        cam.targetTexture = picture;             // it films into a picture, so the money, the map and the speed are not in the video
        cam.fieldOfView = 40f;
        var data = cam.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = true;
        data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;

        FindCar();
        yaw = car.eulerAngles.y;
        StartCoroutine(Film());
    }

    void FindCar()
    {
        var c = PlayerCar.Find();
        if (c != null) car = c.transform;
    }

    void Update()
    {
        var k = Keyboard.current;
        if (k == null || GameState.Paused) return;
        if (driving) Time.timeScale = Slow;
        if (k.cKey.wasPressedThisFrame && encoder == null) view = (view + 1) % Views.Length;
        if (!k.vKey.wasPressedThisFrame) return;
        if (encoder != null) End();
        else if (driving) { StopDriving(); message = "Cancelled.   V = drive again"; }
        else Remember();
    }

    // ---------------------------------------------------------------- 1. you drive

    void Remember()
    {
        FindCar();
        body = car.GetComponent<Rigidbody>();
        wheels = (CarController.Wheel[])typeof(CarController).GetField("wheels", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(car.GetComponent<CarController>());
        drive.Clear();
        message = "";
        driving = true;
        cam.enabled = false;                     // no 4K picture while you drive: the game keeps its normal frame rate
    }

    void StopDriving()
    {
        if (driving) Time.timeScale = 1f;        // the film itself always shows the real speed
        driving = false;
        if (cam != null) cam.enabled = true;
    }

    void FixedUpdate()
    {
        if (!driving) return;
        int n = wheels.Length;
        var s = new Step { at = body.position, turned = body.rotation, wheelAt = new Vector3[n], wheelTurned = new Quaternion[n] };
        for (int i = 0; i < n; i++) wheels[i].collider.GetWorldPose(out s.wheelAt[i], out s.wheelTurned[i]);
        drive.Add(s);
        if (drive.Count * Time.fixedDeltaTime < Seconds + 0.1f) return;
        StopDriving();
        Begin();
    }

    // Puts the car and the wheels where they were at this second of the drive
    void Replay(float time)
    {
        float f = Mathf.Min(time / Time.fixedDeltaTime, drive.Count - 1.001f);
        Step a = drive[(int)f], b = drive[(int)f + 1];
        float t = f - (int)f;
        car.SetPositionAndRotation(Vector3.Lerp(a.at, b.at, t), Quaternion.Slerp(a.turned, b.turned, t));
        for (int i = 0; i < wheels.Length; i++)
            if (wheels[i].visual != null)
                wheels[i].visual.SetPositionAndRotation(Vector3.Lerp(a.wheelAt[i], b.wheelAt[i], t), Quaternion.Slerp(a.wheelTurned[i], b.wheelTurned[i], t));
    }

    void LateUpdate()
    {
        if (car == null || !car.gameObject.activeInHierarchy) FindCar();

        if (encoder != null) Replay(frames / (float)Fps);

        // 20 seconds = the three cameras, one after the other. Each one moves a little while it films.
        int perView = Fps * Seconds / Views.Length;
        int now = encoder == null ? view : (view + frames / perView) % Views.Length;
        float slide = encoder == null ? 0f : (frames % perView) / (float)perView - 0.5f;

        yaw = Mathf.LerpAngle(yaw, car.eulerAngles.y, 1f - Mathf.Exp(-4f * Time.deltaTime));
        Quaternion heading = Quaternion.Euler(0f, yaw, 0f);
        Vector3 at = car.position + heading * (Views[now] + Vector3.forward * slide * 1.6f);

        // Never under the ground
        foreach (var hit in Physics.RaycastAll(at + Vector3.up * 2f, Vector3.down, 8f, ~0, QueryTriggerInteraction.Ignore))
            if (hit.rigidbody == null) at.y = Mathf.Max(at.y, hit.point.y + 0.5f);

        Vector3 look = car.position + Vector3.up * 0.7f - at;
        cam.transform.position = at;
        cam.transform.rotation = Quaternion.LookRotation(look) * Quaternion.Euler(0f, -11f, 0f);    // the car on the right, the menu on the left
    }

    // ---------------------------------------------------------------- 2. it films alone

    void Begin()
    {
        var quality = new H264EncoderAttributes { gopSize = 30, numConsecutiveBFrames = 2, profile = VideoEncodingProfile.H264High };
        var video = new VideoTrackEncoderAttributes(quality) { frameRate = new MediaRational(Fps), width = Width, height = Height, targetBitRate = Mbit * 1000000 };
        encoder = new MediaEncoder(TempFile, video);
        frames = 0;
        message = "";
        Time.captureFramerate = Fps;             // every picture is exactly 1/60 second of the game, even if it takes longer to draw

        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp != null) { sharpness = urp.renderScale; urp.renderScale = 1f; }      // the "sharpness" of the graphics menu must not touch the film

        // Nobody drives now: the car only follows the drive you made
        smooth = body.interpolation;
        body.interpolation = RigidbodyInterpolation.None;
        body.isKinematic = true;
        car.GetComponent<CarController>().enabled = false;
        yaw = drive[0].turned.eulerAngles.y;

        gameCam = Camera.main;                   // the normal picture is not needed: skipping it makes filming faster
        gameMask = gameCam.cullingMask;
        gameCam.cullingMask = 0;

        lines = Object.FindObjectsByType<LineRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var l in lines) l.forceRenderingOff = true;       // no GPS line and no mission lights in the video
    }

    IEnumerator Film()
    {
        var endOfFrame = new WaitForEndOfFrame();
        while (true)
        {
            yield return endOfFrame;
            if (encoder == null || GameState.Paused) continue;
            var before = RenderTexture.active;
            Graphics.Blit(picture, small);
            RenderTexture.active = small;
            frame.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            RenderTexture.active = before;
            encoder.AddFrame(frame);
            if (++frames >= Fps * Seconds) End();
        }
    }

    void End()
    {
        StopEncoder();
        if (frames < Fps * 3) { message = "Too short, not saved. Film at least 3 seconds."; return; }
        Directory.CreateDirectory(Path.GetDirectoryName(Target));
        File.Copy(TempFile, Target, true);
        AssetDatabase.ImportAsset(Target);
        message = "Saved! Stop Play and open the menu to see it.";
    }

    void StopEncoder()
    {
        if (encoder == null) return;
        encoder.Dispose();
        encoder = null;
        Time.captureFramerate = 0;
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp != null) urp.renderScale = sharpness;
        if (gameCam != null) gameCam.cullingMask = gameMask;
        if (car != null)
        {
            body.isKinematic = false;
            body.interpolation = smooth;
            car.GetComponent<CarController>().enabled = true;
        }
        foreach (var l in lines) if (l != null) l.forceRenderingOff = false;
    }

    void OnDestroy()
    {
        StopDriving();
        StopEncoder();
        if (picture != null) { picture.Release(); small.Release(); }
    }

    // The small picture at the top. It is only on your screen, not in the video.
    void OnGUI()
    {
        GUI.depth = -5;
        Vector2 s = GuiKit.Begin();
        float w = encoder != null ? 1280f : 640f;                                         // bigger while it films: there is nothing else to see
        var r = new Rect(s.x / 2f - w / 2f, 20f, w, driving ? 0f : w * 9f / 16f);           // while you drive: only the seconds, so you see the road
        GuiKit.Dim(new Rect(r.x - 4f, r.y - 4f, r.width + 8f, r.height + 54f), 0.8f);
        if (!driving) GUI.DrawTexture(r, picture, ScaleMode.StretchToFill, false);
        string text = encoder != null ? "Filming alone: " + (100 * frames / (Fps * Seconds)) + " %     Don't touch anything     V = stop"
                    : driving ? "DRIVE!  (slow motion)   " + Mathf.CeilToInt(Seconds - drive.Count * Time.fixedDeltaTime) + " s left"
                    : message != "" ? message : "Camera: " + Names[view] + "     C = next     V = start driving";
        GuiKit.Text(new Rect(r.x, r.yMax + 2f, r.width, 44f), text, 24, encoder != null || driving ? new Color(1f, 0.35f, 0.3f) : Color.white);
        GuiKit.End();
    }
}
#endif
