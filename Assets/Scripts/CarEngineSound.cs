using UnityEngine;

// Engine sound that follows the car like a real one: RPM rises with speed, drops when the
// car "shifts gear", revs up with the throttle, and gets quieter when you lift off.
//
// Setup: add this to the Car object (next to CarController), drag in your engine loop(s).
//   - Only one engine sound?  Put it in "Mid Loop". The pitch alone will make it rise and fall.
//   - Better: also add a "Low Loop" (idle / low rpm) and a "High Loop" (high rpm). They crossfade.
//   - Best, if you have a recording of a whole drive: put it in "Real Recording" with its "Rev Map"
//     (a text file that says how fast the engine turns at each moment). Then the loops are not used.
// All clips must be seamless loops. Tip: in each clip's import settings use
// Load Type = Decompress On Load, and keep Force To Mono ticked.
[RequireComponent(typeof(Rigidbody))]
public class CarEngineSound : MonoBehaviour
{
    [Header("Engine loops (seamless)")]
    [SerializeField] AudioClip lowLoop;    // optional: idle / low rpm
    [SerializeField] AudioClip midLoop;    // required
    [SerializeField] AudioClip highLoop;   // optional: high rpm

    [Header("Or one real recording (leave empty to use the loops)")]
    [SerializeField] AudioClip realRecording;
    [SerializeField] TextAsset revMap;
    [Tooltip("How fast the revs may climb. Lower = slower and calmer, higher = more aggressive. 0.2 = about 4 seconds from idle to the red line in first gear.")]
    [Range(0.05f, 0.6f)] [SerializeField] float revClimb = 0.2f;

    [Header("Car")]
    [SerializeField] float topSpeedKmh = 220f;   // only used if there is no CarController (otherwise its top speed is used)
    [SerializeField] int gears = 6;
    [SerializeField] float idleRpm = 0.12f;      // 0..1
    [SerializeField] float upshiftRpm = 0.92f;
    [SerializeField] float downshiftSpeedFactor = 0.7f;

    [Header("Sound")]
    [SerializeField] float volume = 0.8f;
    [SerializeField] float offThrottleVolume = 0.45f;   // how loud it is when you let go of the gas
    [SerializeField] Vector2 pitchSingle = new Vector2(0.6f, 1.9f);    // used when only Mid Loop is set
    [SerializeField] Vector2 pitchLayered = new Vector2(0.85f, 1.4f);  // used with Low / High loops
    [SerializeField] float rpmRiseSpeed = 5f;
    [SerializeField] float rpmFallSpeed = 3f;
    [SerializeField] float loopFade = 0.3f;     // seconds of overlap that hide the loop point

    Rigidbody rb;
    CarController car;
    CrossLoop low, mid, high;
    RecordingPlayer real;
    int gear;
    float rpm, throttle;

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        car = GetComponent<CarController>();
        if (realRecording != null && revMap != null)
        {
            var go = new GameObject("Engine_Real");
            go.transform.SetParent(transform, false);
            go.AddComponent<AudioSource>();
            real = go.AddComponent<RecordingPlayer>();
            if (real.Load(realRecording, revMap.text)) return;   // no loops needed
            Destroy(go);
            real = null;
        }
        mid = MakeLoop("Engine_Mid", midLoop);
        low = MakeLoop("Engine_Low", lowLoop);
        high = MakeLoop("Engine_High", highLoop);
        rpm = idleRpm;
    }

    CrossLoop MakeLoop(string name, AudioClip clip)
    {
        if (clip == null) return null;
        return new CrossLoop(transform, name, clip, loopFade);
    }

    void Update()
    {
        if (real != null) { UpdateReal(); return; }
        if (mid == null) return;

        float kmh = Mathf.Abs(Vector3.Dot(rb.linearVelocity, transform.forward)) * 3.6f;
        float input = car != null ? Mathf.Abs(car.Throttle) : 0f;
        throttle = Mathf.MoveTowards(throttle, input, 4f * Time.deltaTime);

        // Automatic gearbox: each gear covers a slice of the top speed
        int n = Mathf.Max(1, gears);
        float topSpeed = car != null ? car.TopSpeedKmh : topSpeedKmh;
        gear = Mathf.Clamp(gear, 0, n - 1);
        float gearTop = topSpeed * (gear + 1f) / n;
        float speedRpm = Mathf.Clamp01(kmh / gearTop);
        if (speedRpm > upshiftRpm && gear < n - 1) gear++;
        else if (gear > 0 && kmh < topSpeed * gear / n * downshiftSpeedFactor) gear--;
        gearTop = topSpeed * (gear + 1f) / n;
        speedRpm = Mathf.Clamp01(kmh / gearTop);

        // Target rpm: from the road speed, but the throttle can rev it up when slow (like a clutch slipping)
        float target = Mathf.Max(idleRpm + speedRpm * (1f - idleRpm), idleRpm + throttle * 0.45f * (1f - speedRpm));
        float rate = target > rpm ? rpmRiseSpeed : rpmFallSpeed;
        rpm = Mathf.Lerp(rpm, target, 1f - Mathf.Exp(-rate * Time.deltaTime));

        // Crossfade the layers (equal power so the loudness stays even)
        float lowW = 1f - Ramp(0.1f, 0.5f, rpm);     // idle: only Low.  Middle: only Mid.  Near the red line: only High
        float highW = Ramp(0.5f, 0.9f, rpm);
        float midW = Mathf.Clamp01(1f - lowW - highW);
        if (low == null) { midW += lowW; lowW = 0f; }
        if (high == null) { midW += highW; highW = 0f; }

        float vol = volume * Mathf.Lerp(offThrottleVolume, 1f, throttle) * SoundMix.Car;
        Vector2 range = (low != null || high != null) ? pitchLayered : pitchSingle;
        float pitch = Mathf.Lerp(range.x, range.y, rpm);

        Apply(mid, Mathf.Sqrt(midW) * vol, pitch);
        Apply(low, Mathf.Sqrt(lowW) * vol, pitch);
        Apply(high, Mathf.Sqrt(highW) * vol, pitch);
    }

    // 0 below 'from', 1 above 'to', a smooth curve in between
    static float Ramp(float from, float to, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, x));

    static void Apply(CrossLoop l, float vol, float pitch)
    {
        if (l != null) l.Update(vol, pitch);
    }

    // The real recording: we only work out the engine speed and the gas, the player finds the matching moment
    void UpdateReal()
    {
        if (Time.timeScale < 0.01f || AudioListener.pause) { real.Set(rpm, throttle, 0f); return; }   // pause menu, garage

        float forward = Vector3.Dot(rb.linearVelocity, transform.forward) * 3.6f;
        float input = car != null ? car.Throttle : 0f;
        bool braking = Mathf.Abs(forward) > 3f && input * forward < 0f;
        throttle = Mathf.MoveTowards(throttle, braking ? 0f : Mathf.Abs(input), 9f * Time.deltaTime);

        // Real gears: each one is 20% shorter than the next, so the revs drop like in the recording
        int n = Mathf.Max(1, gears);
        float kmh = Mathf.Abs(forward);
        gear = Mathf.Clamp(gear, 0, n - 1);
        bool gas = throttle > 0.5f;
        shiftWait -= Time.deltaTime;
        rpm = Mathf.Max(rpm, real.Idle);
        if (shiftWait <= 0f && gas && gear < n - 1 && rpm > real.RedLine * 0.975f) { gear++; shiftWait = 0.3f; afterShift = rpm * 0.8f; real.Shift(); }
        else if (shiftWait <= 0f && gear > 0 && kmh < (gas ? GearTop(gear - 1) * 0.8f : GearTop(gear) * 0.33f)) { gear--; shiftWait = 0.3f; afterShift = real.RedLine; }

        // The revs follow the speed of the car, but they never climb faster than Rev Climb allows
        float target = Mathf.Clamp(kmh / GearTop(gear), 0f, 1f) * real.RedLine;
        if (shiftWait > 0f) target = Mathf.Min(target, afterShift);
        target = Mathf.Max(target, real.Idle);
        if (target > rpm) rpm = Mathf.MoveTowards(rpm, target, revClimb * real.RedLine * Time.deltaTime);
        else rpm = Mathf.Lerp(rpm, target, 1f - Mathf.Exp(-14f * Time.deltaTime));
        real.Set(rpm, throttle, volume * SoundMix.Car);
    }
    float shiftWait, afterShift;

    // The speed at the red line of a gear
    float GearTop(int g) => (car != null ? car.TopSpeedKmh : topSpeedKmh) * 1.03f * Mathf.Pow(0.8f, Mathf.Max(1, gears) - 1 - g);

    // Plays a recording of a real drive. It always plays the moment where the engine turned as fast as it does now,
    // and lets the recording run on as long as it fits. When it must jump, it blends the two moments.
    class RecordingPlayer : MonoBehaviour
    {
        const float Step = 0.01f;                    // the rev map has one value every 10 ms
        class Take { public int kind; public float start; public float[] revs; }   // kind: 0 gas, 1 lift, 2 idle

        public float Idle { get; private set; } = 100f;
        public float RedLine { get; private set; }

        readonly System.Collections.Generic.List<Take> takes = new System.Collections.Generic.List<Take>();
        readonly System.Collections.Generic.List<float> shifts = new System.Collections.Generic.List<float>();
        readonly double[] recent = new double[3];    // where we jumped to lately, so it does not repeat itself
        float[] sound;
        float clipRate, outRate;
        volatile float revs, gas, volume;
        volatile int wantShift, beat;
        volatile bool ready;

        Take now;
        double pos, oldPos;                          // seconds in the recording
        float speed = 1f, oldSpeed, blend = 1f, match, level, locked;
        int doneShift, recentIndex, lastBeat;
        float quiet;                                 // seconds since the game last spoke to us

        public bool Load(AudioClip clip, string map)
        {
            var all = new float[clip.samples * clip.channels];
            if (!clip.GetData(all, 0)) { Debug.LogWarning("Real Recording: set its Load Type to Decompress On Load. Using the loops instead."); return false; }
            sound = new float[clip.samples];
            for (int i = 0; i < sound.Length; i++) sound[i] = all[i * clip.channels];
            clipRate = clip.frequency;
            outRate = AudioSettings.outputSampleRate;

            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (string line in map.Split('\n'))
            {
                string[] w = line.Trim().Split(' ');
                if (w.Length < 2) continue;
                float start = float.Parse(w[1], inv);
                if (w[0] == "shift") { shifts.Add(start); continue; }
                var t = new Take { kind = w[0] == "gas" ? 0 : w[0] == "lift" ? 1 : 2, start = start, revs = new float[w.Length - 2] };
                for (int i = 0; i < t.revs.Length; i++) { t.revs[i] = float.Parse(w[i + 2], inv); RedLine = Mathf.Max(RedLine, t.revs[i]); }
                if (t.kind == 2) Idle = t.revs[t.revs.Length / 2];
                takes.Add(t);
            }
            if (takes.Count == 0) { Debug.LogWarning("Rev Map: nothing in it. Using the loops instead."); return false; }
            revs = Idle;

            // A silent clip keeps Unity calling OnAudioFilterRead, where we write the real sound
            var s = GetComponent<AudioSource>();
            s.clip = AudioClip.Create("Silence", 4800, 1, 48000, false);
            s.loop = true;
            s.spatialBlend = 0f;
            s.Play();
            ready = true;
            return true;
        }

        void OnEnable() { var s = GetComponent<AudioSource>(); if (s != null) s.Play(); }   // the garage switches cars off and on

        public void Set(float r, float g, float v) { revs = r; gas = g; volume = v; beat++; }
        public void Shift() { wantShift++; }

        // Unity calls this on its sound thread whenever it needs the next bit of sound
        void OnAudioFilterRead(float[] data, int channels)
        {
            if (!ready) return;
            int frames = data.Length / channels;

            // No news from the game (you went to another window, or the editor is paused): be silent too
            if (beat != lastBeat) { lastBeat = beat; quiet = 0f; }
            else quiet += frames / outRate;
            bool asleep = quiet > 0.3f || volume <= 0f;
            if (asleep && level <= 0f) { System.Array.Clear(data, 0, data.Length); return; }
            for (int from = 0; from < frames; from += 256)
            {
                int count = Mathf.Min(256, frames - from);
                Choose(count / outRate);
                float r = revs;
                float goal = Kind() == 2 ? 0.34f : Mathf.Max(0.34f + 0.66f * gas, r > RedLine * 0.55f ? 0.5f : 0f) * (0.8f + 0.2f * Mathf.Min(1f, r / RedLine));
                goal = asleep ? 0f : goal * volume * 0.75f;
                float newLevel = Mathf.MoveTowards(level, goal, 8f * count / outRate);
                for (int i = 0; i < count; i++)
                {
                    float y = Read(pos);
                    pos += speed / outRate;
                    if (blend < 1f)
                    {
                        float k = blend * blend * (3f - 2f * blend);
                        y = (y * k + Read(oldPos) * (1f - k)) / Mathf.Sqrt(k * k + (1f - k) * (1f - k) + 2f * match * k * (1f - k));
                        oldPos += oldSpeed / outRate;
                        blend += 1f / (0.055f * outRate);
                    }
                    y *= Mathf.Lerp(level, newLevel, (float)i / count);
                    for (int c = 0; c < channels; c++) data[(from + i) * channels + c] = y;
                }
                level = newLevel;
            }
        }

        int Kind() => gas > 0.45f ? 0 : revs < Idle * 1.2f ? 2 : 1;

        // Keep playing, or jump to a better moment?
        void Choose(float seconds)
        {
            if (doneShift != wantShift && shifts.Count > 0)
            {
                doneShift = wantShift;
                double at = shifts[doneShift % shifts.Count];
                foreach (var t in takes) if (Revs(t, at) > 0f) { JumpTo(t, at, Mathf.Clamp(revs / Revs(t, at), 0.93f, 1.07f)); locked = 0.24f; break; }
                return;
            }
            if (locked > 0f) { locked -= seconds; return; }         // a real gear change is playing: do not touch it

            int kind = Kind();
            if (now != null && Revs(now, pos) <= 0f)                // did we play on into the next real gear? Then stay there
                foreach (var t in takes) if (t.kind == kind && Revs(t, pos) > 0f) { now = t; break; }

            float f = now != null ? Revs(now, pos) : 0f, want = f > 0f ? revs / f : 9f;
            bool ending = now == null || now.start + now.revs.Length * Step - pos < 0.075f;
            float most = revs < RedLine * 0.4f ? 1.32f : 1.13f;       // low revs: bend the sound a bit further, instead of jumping
            if (now != null && now.kind == kind && !ending && want > 0.88f && want < most)
            {
                speed = Mathf.MoveTowards(speed, want, 4f * seconds);
                return;
            }

            // A little above our speed when the recording climbs, a little below when it falls: then it fits for longer
            float lead = kind == 0 ? 0.085f : kind == 1 ? -0.07f : 0f, best = 99f;
            Take bestTake = null;
            int bestI = 0;
            foreach (var t in takes)
            {
                if (t.kind != kind) continue;
                for (int i = 0; i < t.revs.Length - 8; i++)
                {
                    float score = Mathf.Abs(Mathf.Log(revs / t.revs[i]) - lead) + 0.3f * Mathf.Max(0f, 0.35f - (t.revs.Length - i) * Step);
                    foreach (double u in recent) if (System.Math.Abs(t.start + i * Step - u) < 0.25) score += 0.05f;
                    if (score < best) { best = score; bestTake = t; bestI = i; }
                }
            }
            if (bestTake != null) JumpTo(bestTake, bestTake.start + bestI * Step, Mathf.Clamp(revs / bestTake.revs[bestI], 0.8f, 1.25f));
        }

        // Slide the new moment a tiny bit until its waves line up with the old ones, then blend
        void JumpTo(Take t, double at, float newSpeed)
        {
            match = 0f;
            if (now != null)
            {
                float half = 4f / Mathf.Max(60f, Revs(t, at)), slide = 0f;
                for (float e = -half; e < half; e += 0.000125f)
                {
                    float ab = 0f, aa = 1e-6f, bb = 1e-6f;
                    for (float s = 0f; s < 0.035f; s += 0.00012f)
                    {
                        float a = Read(pos + s * speed), b = Read(at + e + s * newSpeed);
                        ab += a * b; aa += a * a; bb += b * b;
                    }
                    float m = ab / Mathf.Sqrt(aa * bb);
                    if (m > match) { match = m; slide = e; }
                }
                at = System.Math.Min(System.Math.Max(at + slide, t.start), t.start + t.revs.Length * Step - 0.01);
                oldPos = pos; oldSpeed = speed; blend = 0f;
            }
            now = t; pos = at; speed = newSpeed;
            recent[recentIndex++ % recent.Length] = at;
        }

        static float Revs(Take t, double at)
        {
            double i = (at - t.start) / Step;
            if (i < 0 || i >= t.revs.Length - 1) return 0f;
            return Mathf.Lerp(t.revs[(int)i], t.revs[(int)i + 1], (float)(i - (int)i));
        }

        float Read(double at)
        {
            double s = at * clipRate;
            int i = (int)s;
            if (i < 0 || i >= sound.Length - 1) return 0f;
            return sound[i] + (sound[i + 1] - sound[i]) * (float)(s - i);
        }
    }
}
