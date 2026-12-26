using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

/// <summary>
/// Knows all the player's cars and which one is driven. Put ONE on the "Systems" object.
/// - Press Play: the car that is ticked in the Hierarchy is the one you drive. The others are switched off.
/// - The camera, minimap, map streaming, missions, sounds... are connected to that car by themselves.
/// - Pause menu > Change car: the new car appears where the old one was.
/// - The choice is remembered for "Continue" (never when you press Play directly in the map).
/// - The car you start with is yours. The others have a price: you buy them once, and the save file remembers it.
/// A car is any object with CarInput (police cars don't have it).
/// </summary>
[DefaultExecutionOrder(-1000)]          // before every other script, so they all find the right car
public class CarManager : MonoBehaviour
{
    [Serializable]
    public class Entry
    {
        [Tooltip("The name shown in the menu.")]
        public string menuName;
        public GameObject car;
        [Tooltip("Price in DT. 0 = a normal price for this kind of car.")]
        public int price;
    }

    [Tooltip("Filled by itself. You can change the menu names and the order.")]
    [SerializeField] List<Entry> cars = new List<Entry>();

    [Tooltip("For testing: every car is yours. Works only in the Editor, never in the .exe.")]
    [SerializeField] bool allCarsFree;

    const string SaveKey = "racertn_car";
    int first = -1;                                   // the car you start the game with

    public static CarManager Instance { get; private set; }

    public int Count => cars.Count;
    public int Current { get; private set; } = -1;
    public string NameOf(int i) => cars[i].menuName;

    public float TopSpeedOf(int i)
    {
        var c = cars[i].car.GetComponent<CarController>();
        return c != null ? c.TopSpeedKmh : 0f;
    }

    /// <summary>Empty = you may change car now. Otherwise the reason why not.</summary>
    public string WhyNot
    {
        get
        {
            var m = MissionManager.Instance;
            if (m != null && m.State != MissionState.Idle) return "Finish the mission first";
            if (PoliceDirector.Instance != null && PoliceDirector.Instance.Chasing) return "Lose the police first";
            return "";
        }
    }

    // ================================================================ buying

    /// <summary>True when this car is yours: the first car, the one you drive, or one you bought.</summary>
    public bool Owns(int i)
    {
        if (i == first || i == Current || (allCarsFree && Application.isEditor)) return true;
        return SaveSystem.Data != null && SaveSystem.Data.ownedCars.Contains(cars[i].car.name);
    }

    public int PriceOf(int i)
    {
        if (cars[i].price > 0) return cars[i].price;
        string n = cars[i].car.name.ToLowerInvariant();
        if (n.Contains("coupe")) return 8000;
        if (n.Contains("offroad") || n.Contains("4x4")) return 4500;
        if (n.Contains("pickup") || n.Contains("bachee")) return 1500;
        return 2500;
    }

    /// <summary>Takes the money and saves that the car is yours. False (and nothing changes) if you can't buy it now.</summary>
    public bool Buy(int i)
    {
        if (SaveSystem.Data == null || Owns(i) || WhyNot != "" || GameState.Money < PriceOf(i)) return false;
        GameState.Money -= PriceOf(i);
        Keep(i);
        SaveSystem.Save();
        return true;
    }

    public GameObject CarOf(int i) => cars[i].car;

    /// <summary>The saved colours of a car (a new, empty look if it has none).</summary>
    public CarLook LookOf(int i)
    {
        string car = cars[i].car.name;
        CarLook look = SaveSystem.Data != null ? SaveSystem.Data.looks.Find(l => l.car == car) : null;
        return look ?? new CarLook { car = car };
    }

    public void SaveLook(CarLook look)
    {
        if (SaveSystem.Data == null) return;
        SaveSystem.Data.looks.RemoveAll(l => l.car == look.car);
        SaveSystem.Data.looks.Add(look);
    }

    void Keep(int i)
    {
        string car = cars[i].car.name;
        if (SaveSystem.Data != null && !SaveSystem.Data.ownedCars.Contains(car)) SaveSystem.Data.ownedCars.Add(car);
    }

    [ContextMenu("Test: give me 10 000 DT")]
    void TestMoney() { if (Application.isPlaying) GameState.Money += 10000; }

    int wanted = -1;
    bool painted;
    readonly Dictionary<GameObject, List<ParticleSystem>> wasPlaying = new Dictionary<GameObject, List<ParticleSystem>>();

    // ================================================================ start

    void Awake()
    {
        Instance = this;
        FindCars();
        if (cars.Count == 0) { Debug.LogWarning("CarManager: no car with CarInput in the scene."); return; }

        // The ticked car is the one you drive
        int ticked = -1;
        for (int i = 0; i < cars.Count; i++)
        {
            if (!cars[i].car.activeInHierarchy) continue;
            if (ticked < 0) { ticked = i; continue; }
            Debug.LogWarning("CarManager: two cars are ticked. Driving " + cars[ticked].menuName + ", switching off " + cars[i].menuName + ".");
            cars[i].car.SetActive(false);
        }
        if (ticked < 0)
        {
            ticked = 0;
            cars[0].car.SetActive(true);
            Debug.LogWarning("CarManager: no car was ticked, using " + cars[0].menuName + ".");
        }
        Current = first = ticked;
        AddMissingScripts(cars[ticked].car);

        int start = ticked;
        if (SaveSystem.Mode == StartMode.Continue)
        {
            string saved = PlayerPrefs.GetString(SaveKey, "");
            for (int i = 0; i < cars.Count; i++) if (cars[i].car.name == saved) start = i;
        }
        if (start != ticked) Swap(start);
        else Connect(cars[ticked].car);
        Remember();
        Debug.Log("CarManager: driving " + cars[Current].menuName + " (" + cars.Count + " cars found).");
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // Adds the cars that are not in the list yet, in the order of the Hierarchy
    void FindCars()
    {
        cars.RemoveAll(e => e == null || e.car == null || e.car.GetComponent<CarInput>() == null);
        var found = new List<CarInput>(FindObjectsByType<CarInput>(FindObjectsInactive.Include, FindObjectsSortMode.None));
        found.Sort((a, b) => a.transform.GetSiblingIndex().CompareTo(b.transform.GetSiblingIndex()));
        foreach (var input in found)
        {
            GameObject go = input.gameObject;
            if (cars.Exists(e => e.car == go)) continue;
            string label = go.name == "Car" ? "Kouki's car" : char.ToUpper(go.name[0]) + go.name.Substring(1);
            cars.Add(new Entry { menuName = label, car = go });
        }
    }

    void Reset() => FindCars();                       // fills the list when you add the script

    [ContextMenu("Find the cars again")]
    void FindAgain() => FindCars();

    // ================================================================ changing car

    /// <summary>Drive another car. It happens on the next frame.</summary>
    public void Drive(int index)
    {
        if (index >= 0 && index < cars.Count && Owns(index)) wanted = index;
    }

    void Update()
    {
        if (!painted)                                 // first frame: the save file is loaded now, put the saved colours on the cars
        {
            painted = true;
            for (int c = 0; c < cars.Count; c++) CarLooks.Apply(cars[c].car.GetComponent<CarPaint>(), LookOf(c));
        }

        if (wanted < 0) return;
        int i = wanted;
        wanted = -1;
        if (i == Current || WhyNot != "") return;
        Keep(Current);                                // an old save has no list of cars: the car you leave stays yours
        Swap(i);
        Remember();
    }

    void Swap(int index)
    {
        GameObject from = cars[Current].car, to = cars[index].car;
        Vector3 pos = from.transform.position;
        float yaw = from.transform.eulerAngles.y;

        // Smoke does not start again by itself when a car comes back, so remember what was running
        var running = new List<ParticleSystem>();
        foreach (var ps in from.GetComponentsInChildren<ParticleSystem>()) if (ps.isPlaying) running.Add(ps);
        wasPlaying[from] = running;

        from.SetActive(false);
        to.SetActive(true);
        AddMissingScripts(to);
        Current = index;

        foreach (var w in to.GetComponentsInChildren<WheelCollider>()) w.ConfigureVehicleSubsteps(5f, 12, 15);
        List<ParticleSystem> again;
        if (wasPlaying.TryGetValue(to, out again))
            foreach (var ps in again) if (ps != null) ps.Play();

        to.GetComponent<CarReset>().TeleportTo(pos, yaw);
        Connect(to);
        Debug.Log("CarManager: now driving " + cars[index].menuName + ".");
    }

    void Remember()
    {
        if (SaveSystem.Mode != StartMode.None) PlayerPrefs.SetString(SaveKey, cars[Current].car.name);
    }

    // Missions, crashes and the R key need these on every car
    static void AddMissingScripts(GameObject car)
    {
        Need<CarReset>(car);
        Need<CargoHealth>(car);
        Need<CrashFeedback>(car);
    }

    static void Need<T>(GameObject car) where T : Component
    {
        if (car.GetComponent<T>() != null) return;
        car.AddComponent<T>();
        Debug.Log("CarManager: " + car.name + " had no " + typeof(T).Name + ", added one with the default values.");
    }

    // ================================================================ connecting the other scripts

    // Looks in every script of the scene for a link to one of the other cars, and points it to this one.
    // So no script has to be changed, and new scripts are handled too.
    void Connect(GameObject car)
    {
        var all = FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        Transform body = car.transform;
        foreach (var script in all)
        {
            if (script == null || script == this) continue;
            Type type = script.GetType();
            if (type.Assembly != typeof(CarManager).Assembly) continue;      // only our own scripts
            if (CarOf(script.transform) != null) continue;                   // a car's own scripts keep their links

            // These can be empty in the Inspector
            if (script is ChaseCamera) Fill(script, "target", body);
            else if (script is MinimapCamera)
            {
                Fill(script, "target", body);
                Fill(script, "targetBody", car.GetComponent<Rigidbody>());
            }
            else if (script is ChunkStreamer) Fill(script, "player", body);

            Relink(script, type, car, 0);
        }
    }

    const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    static void Fill(object script, string field, UnityEngine.Object value)
    {
        FieldInfo f = script.GetType().GetField(field, Own);
        if (f == null) Debug.LogWarning("CarManager: " + script.GetType().Name + " has no '" + field + "' any more.");
        else f.SetValue(script, value);
    }

    void Relink(object owner, Type type, GameObject car, int depth)
    {
        foreach (FieldInfo f in FieldsOf(type))
        {
            object value = f.GetValue(owner);
            if (value == null) continue;

            var obj = value as UnityEngine.Object;
            if (!ReferenceEquals(obj, null))
            {
                UnityEngine.Object other = Same(obj, car);
                if (other != null) f.SetValue(owner, other);
                continue;
            }

            var list = value as IList;
            if (list == null) { if (depth < 2) Relink(value, value.GetType(), car, depth + 1); continue; }
            for (int i = 0; i < list.Count; i++)
            {
                object item = list[i];
                if (item == null) continue;
                var o = item as UnityEngine.Object;
                if (!ReferenceEquals(o, null))
                {
                    UnityEngine.Object other = Same(o, car);
                    if (other != null) list[i] = other;
                }
                else if (depth < 2) Relink(item, item.GetType(), car, depth + 1);
            }
        }
    }

    // The same thing on the new car, or null if 'o' does not belong to another player car
    UnityEngine.Object Same(UnityEngine.Object o, GameObject car)
    {
        if (o == null) return null;
        var go = o as GameObject;
        var part = o as Component;
        Transform t = go != null ? go.transform : part != null ? part.transform : null;
        if (t == null) return null;
        GameObject old = CarOf(t);
        if (old == null || old == car) return null;

        Transform place = car.transform;
        if (t != old.transform)
        {
            string path = t.name;
            for (Transform p = t.parent; p != null && p != old.transform; p = p.parent) path = p.name + "/" + path;
            Transform child = car.transform.Find(path);
            if (child != null) place = child;
        }
        if (go != null) return place.gameObject;
        if (part is Transform) return place;
        return place.GetComponent(part.GetType());
    }

    GameObject CarOf(Transform t)
    {
        foreach (var e in cars) if (t == e.car.transform || t.IsChildOf(e.car.transform)) return e.car;
        return null;
    }

    // ---------------------------------------------------------------- which fields of a script can hold a car

    static readonly Dictionary<Type, List<FieldInfo>> fieldCache = new Dictionary<Type, List<FieldInfo>>();

    static List<FieldInfo> FieldsOf(Type type)
    {
        List<FieldInfo> result;
        if (fieldCache.TryGetValue(type, out result)) return result;
        result = new List<FieldInfo>();
        fieldCache[type] = result;
        for (Type t = type; t != null && t.Assembly == typeof(CarManager).Assembly; t = t.BaseType)
            foreach (FieldInfo f in t.GetFields(Own))
                if (!f.IsInitOnly || !IsLink(f.FieldType)) if (CanHoldCar(f.FieldType, 0)) result.Add(f);
        return result;
    }

    static bool IsLink(Type t) => t == typeof(GameObject) || typeof(Component).IsAssignableFrom(t);

    static bool CanHoldCar(Type t, int depth)
    {
        if (IsLink(t)) return true;
        if (t.IsArray) return t.GetArrayRank() == 1 && CanHoldCar(t.GetElementType(), depth);
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>)) return CanHoldCar(t.GetGenericArguments()[0], depth);
        // our own small data classes, for example the shots of a cutscene
        if (!t.IsClass || t.Assembly != typeof(CarManager).Assembly || typeof(UnityEngine.Object).IsAssignableFrom(t)) return false;
        if (typeof(Delegate).IsAssignableFrom(t) || depth >= 2) return false;
        foreach (FieldInfo f in t.GetFields(Own)) if (CanHoldCar(f.FieldType, depth + 1)) return true;
        return false;
    }
}
