using System;
using HarmonyLib;
using UnityEngine;

namespace LegacyPatcher;

/// <summary>
/// A hit error meter drawn like 3.4.0's and an accuracy readout like Topaz's, which 1.8.0 lacks. Each hit comes from the
/// game's own judgement (scrMisc.GetHitMargin), so async input and passed midspins show too.
/// X-Accuracy is worked out here with 3.4.0's weights for each judgement (see <see cref="XWeight"/>), averaged over hits.
/// </summary>
public static class Overlays
{
    internal static void Patch(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(scrMisc), nameof(scrMisc.GetHitMargin)), postfix: new HarmonyMethod(typeof(Overlays), nameof(OnJudged)));
        h.Patch(AccessTools.Method(typeof(scrController), "Awake_Rewind"), postfix: new HarmonyMethod(typeof(Overlays), nameof(Reset)));
        if (_view == null)
        {
            Reset();
            var go = new GameObject("LegacyPatcher overlays");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _view = go.AddComponent<View>();
        }
    }

    static View? _view;

    internal static void Remove()
    {
        if (_view != null) UnityEngine.Object.Destroy(_view.gameObject);
        _view = null;
    }

    /// <summary>3.4.0's X-Accuracy weight for a judgement: Perfect 1, Early/Late Perfect 0.75, Very Early/Late 0.4, Too Early/Late 0.2.</summary>
    public static double XWeight(HitMargin m) => m switch
    {
        HitMargin.Perfect => 1,
        HitMargin.EarlyPerfect or HitMargin.LatePerfect => 0.75,
        HitMargin.VeryEarly or HitMargin.VeryLate => 0.4,
        _ => 0.2,
    };


    // 3.4.0's meter bands, from the middle out, as fractions of its half width: Perfect, Early/Late Perfect,
    // Very Early/Late, and a red tip for Too Early/Late.
    const float GreenTo = 0.475f, YellowTo = 0.71f, SalmonTo = 0.953f;
    static readonly Color Green = Hex(0x5EFF4E), Yellow = Hex(0xFDFF4D), Salmon = Hex(0xFE6F4D), Red = Hex(0xFF0000);
    static Color Hex(int rgb) => new(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);

    static Color BandAt(float t)
    {
        t = Math.Abs(t);
        return t <= GreenTo ? Green : t <= YellowTo ? Yellow : t <= SalmonTo ? Salmon : Red;
    }

    /// <summary>
    /// Where a hit sits on the meter, from -1 (early edge) to 1 (late edge), given how late it was and 1.8.0's Perfect,
    /// Early/Late Perfect and counted windows (all in degrees): each judgement lands in its own band.
    /// </summary>
    public static float MeterPosition(double late, double pure, double perfect, double counted)
    {
        double a = Math.Abs(late), t =
            a <= pure ? a / pure * GreenTo
            : a <= perfect ? GreenTo + (a - pure) / (perfect - pure) * (YellowTo - GreenTo)
            : a <= counted ? YellowTo + (a - perfect) / (counted - perfect) * (SalmonTo - YellowTo)
            : (SalmonTo + 1) / 2;
        return (float)(late < 0 ? -t : t);
    }

    const int MaxTicks = 60;
    const float TickLife = 4f, Sensitivity = 0.2f;
    static readonly float[] TickPos = new float[MaxTicks], TickAt = new float[MaxTicks];
    // Hits since the level (re)started, and how many were Perfect or Early/Late Perfect, for Accuracy: 1.8.0's own count
    // also holds the tiles before the one play started from, as Perfects, so it reads over 100% there.
    static int _next, _hits, _counted, _perfects;
    static double _xScore;
    static float _hand, _handShown; // the arrow's target, and where it is drawn as it eases there

    static void Reset()
    {
        _hits = _counted = _perfects = 0;
        _xScore = 0;
        _hand = _handShown = 0;
        for (int i = 0; i < MaxTicks; i++) TickAt[i] = -TickLife;
    }

    static void OnJudged(float hitangle, float refangle, bool isCW, float bpmTimesSpeed, float conductorPitch, HitMargin __result)
    {
        if (!scrController.isGameWorld) return;
        double late = (hitangle - refangle) * (isCW ? 1 : -1) * Mathf.Rad2Deg;
        float at = MeterPosition(late,
            scrMisc.GetAdjustedAngleBoundary(HitMarginGeneral.Pure, bpmTimesSpeed, conductorPitch),
            scrMisc.GetAdjustedAngleBoundary(HitMarginGeneral.Perfect, bpmTimesSpeed, conductorPitch),
            scrMisc.GetAdjustedAngleBoundary(HitMarginGeneral.Counted, bpmTimesSpeed, conductorPitch));
        _hits++;
        if (__result is HitMargin.Perfect or HitMargin.EarlyPerfect or HitMargin.LatePerfect) _counted++;
        if (__result == HitMargin.Perfect) _perfects++;
        _xScore += XWeight(__result);
        _hand = Mathf.Lerp(_hand, at, Sensitivity);
        TickPos[_next] = at;
        TickAt[_next] = Time.unscaledTime;
        _next = (_next + 1) % MaxTicks;
    }

    static readonly Func<scnEditor, bool> EditorPlaying =
        AccessTools.MethodDelegate<Func<scnEditor, bool>>(AccessTools.PropertyGetter(typeof(scnEditor), "playMode"));

    static bool Shown()
    {
        var c = scrController.instance;
        if (c == null || !scrController.isGameWorld) return false;
        return scnEditor.instance == null || EditorPlaying(scnEditor.instance);
    }
    sealed class View : MonoBehaviour
    {
        Texture2D? _arc;
        GUIStyle? _text;
        string _shown = "";
        int _shownHits = -1;

        void Awake() => useGUILayout = false; // no controls: only Repaint draws

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            var s = LegacyPatcher.Settings;
            if (s == null || !(s.HitMeter || s.Accuracy) || !Shown()) return;
            var keep = GUI.color;
            _handShown = Mathf.Lerp(_handShown, _hand, 1 - Mathf.Exp(-Time.unscaledDeltaTime * 10)); // eases in about 0.3 s
            if (s.HitMeter && s.MeterShape == MeterShape.Straight) DrawStraight();
            else if (s.HitMeter) DrawCurved();
            GUI.color = keep;
            if (s.Accuracy) DrawAccuracy();
        }

        // Each live tick: its place on the meter and its band's color, fading out over TickLife.
        static void Ticks(Action<float, Color> draw)
        {
            float now = Time.unscaledTime;
            for (int i = 0; i < MaxTicks; i++)
            {
                float age = now - TickAt[i];
                if (age >= TickLife) continue;
                var c = BandAt(TickPos[i]);
                c.a = 1 - age / TickLife;
                draw(TickPos[i], c);
            }
        }

        // 3.4.0's straight meter: the bands as a flat bar, ticks above it, the average as a chevron below.
        void DrawStraight()
        {
            float half = Screen.height * 0.16f, cx = Screen.width / 2f, cy = Screen.height - Screen.height * 0.06f;
            float bar = half * 0.085f, w = Mathf.Max(2, half * 0.02f);
            // Widest first, each over the last, so no gap shows between bands at fractional pixel edges.
            void Band(float to, Color c) => Rect(new Rect(cx - to * half, cy - bar / 2, 2 * to * half, bar), c);
            Band(1, Red);
            Band(SalmonTo, Salmon);
            Band(YellowTo, Yellow);
            Band(GreenTo, Green);
            float top = cy - bar / 2 - half * 0.04f, tall = half * 0.1f;
            Ticks((t, c) => Rect(new Rect(cx + t * half - w / 2, top - tall, w, tall), c));
            Chevron(cx + _handShown * half, cy + bar / 2 + half * 0.055f, 0, half * 0.065f, w);
        }

        // 3.4.0's curved meter: the bands as a thin ring over ±60°, ticks outside it, the average as a chevron inside.
        void DrawCurved()
        {
            _arc ??= Arc();
            float r = Screen.height * 0.12f, cx = Screen.width / 2f, cy = Screen.height - Screen.height * 0.03f, w = Mathf.Max(2, r * 0.02f);
            Rect(new Rect(cx - r, cy - r, 2 * r, r), Color.white, _arc);
            Ticks((t, c) => Line(cx, cy, t * 60, r * 1.03f, r * 1.13f, w, c));
            float a = _handShown * 60 * Mathf.Deg2Rad;
            Chevron(cx + Mathf.Sin(a) * r * 0.8f, cy - Mathf.Cos(a) * r * 0.8f, _handShown * 60, r * 0.065f, w);
        }

        static void Rect(Rect rect, Color c, Texture? tex = null)
        {
            GUI.color = c;
            GUI.DrawTexture(rect, tex ?? Texture2D.whiteTexture);
        }

        // A bar from `from` to `to` out of the pivot, turned `degrees` clockwise from straight up.
        static void Line(float cx, float cy, float degrees, float from, float to, float width, Color color)
        {
            var m = GUI.matrix;
            GUIUtility.RotateAroundPivot(degrees, new Vector2(cx, cy));
            Rect(new Rect(cx - width / 2, cy - to, width, to - from), color);
            GUI.matrix = m;
        }

        // A white "^" with its tip at (x, y), turned `degrees` clockwise.
        static void Chevron(float x, float y, float degrees, float size, float stroke)
        {
            var m = GUI.matrix;
            GUIUtility.RotateAroundPivot(degrees, new Vector2(x, y));
            for (float side = -45f; side <= 45f; side += 90f)
            {
                var m2 = GUI.matrix;
                GUIUtility.RotateAroundPivot(side, new Vector2(x, y));
                Rect(new Rect(x - stroke / 2, y - stroke / 2, stroke, size), Color.white);
                GUI.matrix = m2;
            }
            GUI.matrix = m;
        }

        // The ring: ±60° around the top, 8% of the radius thick, in 3.4.0's bands.
        static Texture2D Arc()
        {
            const int W = 512, H = 256;
            const float inner = 0.92f;
            var t = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float dx = x + 0.5f - W / 2f, dy = y + 0.5f, d = Mathf.Sqrt(dx * dx + dy * dy) / (W / 2f);
                float a = Mathf.Atan2(dx, dy) * Mathf.Rad2Deg / 60f;
                if (d < inner || d > 1f || Math.Abs(a) > 1f) continue;
                var c = BandAt(a);
                c.a = Mathf.Clamp01((1f - d) * W / 2f) * Mathf.Clamp01((d - inner) * W / 2f) * Mathf.Clamp01((1f - Math.Abs(a)) * 120f);
                px[y * W + x] = c;
            }
            t.SetPixels32(px);
            t.Apply();
            return t;
        }

        void DrawAccuracy()
        {
            float size = Screen.height * 0.028f;
            _text ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperRight, richText = false };
            _text.fontSize = Mathf.RoundToInt(size);
            // 1.8.0's formula (Perfect and Early/Late Perfect out of all hits, plus 0.01% a Perfect) over the hits played.
            if (_shownHits != _hits)
            {
                string acc = _hits == 0 ? "100.00%" : $"{((double)_counted / _hits + _perfects * 0.0001) * 100:F2}%";
                string x = _hits == 0 ? "100.00%" : $"{_xScore * 100 / _hits:F2}%";
                _shown = $"Accuracy  {acc}\nX-Accuracy  {x}";
                _shownHits = _hits;
            }
            var rect = new Rect(0, size * 0.8f, Screen.width - size * 0.8f, size * 3);
            var keep = GUI.color;
            GUI.color = new Color(0, 0, 0, 0.6f);
            GUI.Label(new Rect(rect.x + 1.5f, rect.y + 1.5f, rect.width, rect.height), _shown, _text);
            GUI.color = Color.white;
            GUI.Label(rect, _shown, _text);
            GUI.color = keep;
        }
    }
}
