using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>What the player chose for one car. -1 = as the car was made. It is written in the save file.</summary>
[Serializable]
public class CarLook
{
    public string car = "";
    public int paint = -1, finish = -1, rims = -1, windows = -1;
}

/// <summary>
/// The colours and finishes of the garage, and how to put them on a car.
/// To add a colour: add a line to the list. Nothing to add to the scene.
/// </summary>
public static class CarLooks
{
    public static readonly Color[] Paints =
    {
        new Color32(228, 228, 224, 255), new Color32(128, 133, 140, 255), new Color32(58, 62, 68, 255),   new Color32(14, 15, 17, 255),
        new Color32(158, 18, 22, 255),   new Color32(92, 14, 28, 255),    new Color32(206, 84, 16, 255),  new Color32(222, 168, 22, 255),
        new Color32(24, 96, 168, 255),   new Color32(18, 36, 96, 255),    new Color32(30, 134, 136, 255), new Color32(26, 74, 44, 255),
        new Color32(182, 156, 116, 255),
    };

    public static readonly string[] Finishes = { "Gloss", "Metallic", "Satin", "Matte" };
    static readonly float[] metal = { 0.05f, 0.65f, 0.25f, 0f };
    static readonly float[] shine = { 0.82f, 0.68f, 0.42f, 0.12f };

    public static readonly Color[] Rims =
    {
        new Color32(196, 199, 204, 255), new Color32(96, 101, 110, 255), new Color32(18, 18, 20, 255), new Color32(236, 236, 232, 255),
        new Color32(190, 142, 52, 255),  new Color32(150, 20, 24, 255),
    };

    public static readonly string[] Windows = { "Clear", "Dark", "Black" };
    static readonly float[] tint = { 1f, 0.4f, 0.08f };

    // How every car looked before the player changed anything
    class Original { public Color paint, rims, windows; public float metal, shine, rimMetal, rimShine; }
    static readonly Dictionary<CarPaint, Original> originals = new Dictionary<CarPaint, Original>();

    // Unity keeps static values between two Plays. Forget them, so the colours of the Inspector are read again.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Forget() => originals.Clear();

    /// <summary>Puts a look on a car. Everything that is -1 goes back to the original.</summary>
    public static void Apply(CarPaint p, CarLook look)
    {
        if (p == null) return;
        Original o = OriginalOf(p);

        p.paintColor = !Has(look.paint, Paints) ? o.paint : Paints[look.paint];
        p.paintMetallic = !Has(look.finish, metal) ? o.metal : metal[look.finish];
        p.paintShine = !Has(look.finish, shine) ? o.shine : shine[look.finish];
        p.rimColor = !Has(look.rims, Rims) ? o.rims : Rims[look.rims];
        p.rimMetallic = !Has(look.rims, Rims) ? o.rimMetal : 0.6f;
        p.rimShine = !Has(look.rims, Rims) ? o.rimShine : 0.6f;
        p.windowTint = !Has(look.windows, tint) ? o.windows : Color.white * tint[look.windows];
        p.Apply();
    }

    static bool Has(int i, Array list) => i >= 0 && i < list.Length;

    public static Color OriginalPaint(CarPaint p) => OriginalOf(p).paint;
    public static Color OriginalRims(CarPaint p) => OriginalOf(p).rims;

    static Original OriginalOf(CarPaint p)
    {
        Original o;
        if (originals.TryGetValue(p, out o)) return o;
        o = new Original
        {
            paint = p.paintColor, metal = p.paintMetallic, shine = p.paintShine, windows = p.windowTint,
            rims = p.rimColor, rimMetal = p.rimMetallic, rimShine = p.rimShine
        };
        originals[p] = o;
        return o;
    }
}
