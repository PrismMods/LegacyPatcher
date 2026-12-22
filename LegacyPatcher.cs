using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using Celestine;
using HarmonyLib;
using UnityEngine;

namespace LegacyPatcher;

/// <summary>
/// Fixes for old ADOFAI versions, one class per fix. Today: ADOFAI 1.8.0's level editor, made to behave like the
/// current one (<see cref="SpacePlays"/>, <see cref="RestartFromStart"/>), its play judged at each key press
/// (<see cref="AsyncInput"/>), and 3.4.0's hit keys (<see cref="HitKeys"/>). Each can be turned off in Celestine's menu.
/// </summary>
public class LegacyPatcher : Mod
{
    internal static ILog? Log;
    internal static Settings Settings = new();
    ModContext _ctx = null!;
    bool _on;

    public override bool CanToggle => true;

    public override void OnLoad(ModContext ctx)
    {
        _ctx = ctx;
        Log = ctx.Log;
        // 7th Beat Games' modding rules: the game's own log must say it is modded.
        UnityEngine.Debug.Log($"This game is modded (LegacyPatcher {OwnVersion()}).");
        Settings = ctx.Settings<Settings>();
        OnEnable();
    }

    // The version in mod.json, next to this DLL.
    static string OwnVersion()
    {
        try
        {
            var json = System.IO.File.ReadAllText(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(LegacyPatcher).Assembly.Location)!, "mod.json"));
            return System.Text.RegularExpressions.Regex.Match(json, "\"version\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
        }
        catch (Exception) { return "?"; }
    }

    public override void OnEnable() { _on = true; Patch(); }
    public override void OnDisable() { _on = false; Overlays.Remove(); } // Celestine unpatches

    public override void OnSettingsChanged()
    {
        if (!_on) return;
        _ctx.Harmony.UnpatchSelf();
        Patch();
    }

    void Patch()
    {
        var h = _ctx.Harmony;
        EditorClick.Patch(h);
        SaveColors.Patch(h);
        if (Settings.HitMeter || Settings.Accuracy) Overlays.Patch(h);
        if (Settings.SpacePlays) SpacePlays.Patch(h);
        if (Settings.Restart) RestartFromStart.Patch(h);
        if (Settings.MoreHitKeys) HitKeys.Patch(h);
        if (Settings.SmoothClock) SmoothClock.Patch(h);
        if (Settings.Multipress) Multipress.Patch(h);
        SmoothClock.On = Settings.SmoothClock;
        if (Settings.AsyncInput) AsyncInput.Patch(h);
        AsyncInput.MoreKeys = Settings.MoreHitKeys;
        Log?.Info($"LegacyPatcher: space plays {Settings.SpacePlays}, restart {Settings.Restart}, async {Settings.AsyncInput}, " +
            $"more hit keys {Settings.MoreHitKeys}, smooth clock {Settings.SmoothClock}, multipress {Settings.Multipress}");
    }
}

public enum MeterShape { Curved, Straight }

/// <summary>Each fix on or off, in Celestine's menu.</summary>
public sealed class Settings
{
    [Toggle("Space plays in the editor", Tooltip = "Space plays from the selected tile and Shift+Space makes a 360° tile, as in later versions.")]
    public bool SpacePlays = true;

    [Toggle("Restart where play started", Tooltip = "After a death in the editor, play starts again from the tile it started on (or the last checkpoint) instead of getting stuck.")]
    public bool Restart = true;

    [Toggle("Async input (macOS)", Tooltip = "Each key press is judged when it happened, not at the next frame. Needs Input Monitoring for the game.")]
    public bool AsyncInput = true;


    [Toggle("Forgive a double press", Tooltip = "Right after a hit, the first press that comes too early isn't judged on short tiles (under 90°, or under 40 ms), as 3.4.0's multipress. Off: 1.8.0 marks it Too Early and fills the fail bar.")]
    public bool Multipress = true;

    [Toggle("Smooth song clock", Tooltip = "1.8.0's song clock jumps up to 11 ms back and forth every frame (it snaps to each audio buffer), so the planet moves and hits are judged unevenly. Smoothed, with the same average timing, so calibration stays.")]
    public bool SmoothClock = true;

    [Toggle("More hit keys", Tooltip = "Tab, Option, `, [, ], 0-7, End and F1-F11 also hit, as with 3.4.0's async input. Off: 1.8.0's keys. Escape, F12, Print Screen and Command never hit; in level select, Up, Down, R and Delete still move.")]
    public bool MoreHitKeys = true;

    [Toggle("Hit error meter", Tooltip = "A meter at the bottom while playing: a tick for each hit, placed by how early or late it was and colored by its judgement, and an arrow at your average timing.")]
    public bool HitMeter = true;

    [Dropdown("Meter shape", Tooltip = "Curved or straight, as 3.4.0's two meter shapes.")]
    public MeterShape MeterShape = MeterShape.Curved;

    [Toggle("Accuracy and X-Accuracy", Tooltip = "Accuracy and X-Accuracy at the top right while playing. X-Accuracy weighs each hit as 3.4.0 does: Perfect 100%, Early/Late Perfect 75%, Very Early/Late 40%, Too Early/Late 20%.")]
    public bool Accuracy = true;
}

/// <summary>
/// 3.4.0's multipress: right after a hit, the first press that comes too early is not judged when the tile is short.
/// 1.8.0 judged it Too Early (a miss mark and fail-bar damage), so two keys pressed almost together cost a miss.
/// </summary>
public static class Multipress
{
    static bool _firstAfterHit;
    static scrPlanet? _before;

    internal static void Patch(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(scrController), "Hit"), prefix: new HarmonyMethod(typeof(Multipress), nameof(HitPrefix)),
            postfix: new HarmonyMethod(typeof(Multipress), nameof(HitPostfix)));
        h.Patch(AccessTools.Method(typeof(scrController), "Awake_Rewind"), postfix: new HarmonyMethod(typeof(Multipress), nameof(Reset)));
    }

    static void Reset() => _firstAfterHit = false;

    static bool HitPrefix(scrController __instance)
    {
        var planet = _before = __instance.chosenplanet;
        if (!scrController.isGameWorld || planet == null || planet.currfloor == null) return true;
        var cond = scrConductor.instance;
        float pitch = cond.song.pitch;
        // SwitchChosen's own hit window.
        double margin = Math.Max(scrMisc.GetAdjustedAngleBoundary(GCS.perfectOnlyMode ? HitMarginGeneral.Perfect : HitMarginGeneral.Counted,
            (float)(cond.bpm * __instance.speed), pitch) * Mathf.Deg2Rad, (GCS.perfectOnlyMode ? GCS.HITMARGIN_PERFECT : GCS.HITMARGIN_COUNTED) * Mathf.Deg2Rad);
        double early = (planet.targetExitAngle - planet.angle) * (__instance.isCW ? 1 : -1);
        if (early <= margin) return true; // a hit, or late
        bool first = _firstAfterHit;
        _firstAfterHit = false;
        var f = planet.currfloor;
        double tileAngle = scrMisc.GetAngleMoved((float)f.entryangle, (float)f.exitangle, !f.isCCW);
        if (Math.Abs(tileAngle) <= 1e-6 && !f.midSpin) tileAngle = 2 * Math.PI; // as the game draws it: a full turn
        double tileSeconds = tileAngle / (Math.PI * __instance.speed) * cond.crotchet / pitch;
        return !(first && Forgiven(tileAngle, tileSeconds, Time.unscaledDeltaTime));
    }

    static void HitPostfix(scrController __instance)
    {
        if (__instance.chosenplanet != _before) _firstAfterHit = true;
    }

    /// <summary>
    /// Whether 3.4.0 lets a multipress go without damage: the tile is under 90°, or under 40 ms, or under 3.5 frames.
    /// </summary>
    public static bool Forgiven(double tileAngle, double tileSeconds, double frameSeconds) =>
        !(tileAngle > 1.5690509853884578 && tileSeconds > 3.5 * frameSeconds && tileSeconds > 0.04);
}

/// <summary>
/// 1.8.0's conductor moves its clock (_dspTime) on frame time and sets it to AudioSettings.dspTime at every audio buffer
/// (21 ms at 1024 samples, 48 kHz), so the song position wobbles about ±11 ms from frame to frame. Here its dspTime is
/// that clock's running average against wall time: no wobble, the same average, so calibration still holds.
/// </summary>
public static class SmoothClock
{
    /// <summary>The Stopwatch time the conductor's song position refers to this frame, while on.</summary>
    internal static long FrameTicks;
    internal static volatile bool On;
    const double Tau = 0.5; // seconds the average spans
    static double _offset, _lastWall;
    static bool _has, _fresh;

    internal static void Patch(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(scrConductor), "Update"), prefix: new HarmonyMethod(typeof(SmoothClock), nameof(UpdatePrefix)));
        h.Patch(AccessTools.PropertyGetter(typeof(scrConductor), "dspTime"), postfix: new HarmonyMethod(typeof(SmoothClock), nameof(DspTimePostfix)));
    }

    // The conductor sets _dspTime first thing in Update, then reads dspTime: that first read is this frame's clock.
    static void UpdatePrefix() => _fresh = true;

    static void DspTimePostfix(ref double __result)
    {
        // Paused, the game's clock stands still: running on would judge the first hits after it up to 50 ms late.
        if (AudioListener.pause) { _has = _fresh = false; return; }
        if (_fresh)
        {
            _fresh = false;
            FrameTicks = Stopwatch.GetTimestamp();
            double wall = FrameTicks / (double)Stopwatch.Frequency;
            _offset = Follow(_offset, __result - wall, _has ? wall - _lastWall : -1);
            _has = true;
            _lastWall = wall;
        }
        if (_has) __result = _offset + FrameTicks / (double)Stopwatch.Frequency;
    }

    /// <summary>
    /// The average clock-minus-wall offset after one more frame: jumps to <paramref name="sample"/> on the first frame
    /// (<paramref name="dt"/> &lt; 0), after a stall, or when the clock moved 50 ms or more (paused, unfocused, seek).
    /// </summary>
    public static double Follow(double average, double sample, double dt) =>
        dt < 0 || dt > 0.25 || Math.Abs(sample - average) > 0.05 ? sample : average + (sample - average) * (1 - Math.Exp(-dt / Tau));
}

/// <summary>
/// 3.4.0's hit keys for the game's own input: 1.8.0 drops a frame's presses when any of 29 keys is down
/// (scrController.CheckForSpecialInputKeysOrPause); 3.4.0's async keyboard skips only Print Screen, F12 and Command.
/// </summary>
public static class HitKeys
{
    static readonly KeyCode[] NeverHit = { KeyCode.Print, KeyCode.F12, KeyCode.LeftCommand, KeyCode.RightCommand };
    static readonly KeyCode[] LevelSelect = { KeyCode.UpArrow, KeyCode.DownArrow, KeyCode.R, KeyCode.Delete };

    internal static void Patch(Harmony h) =>
        h.Patch(AccessTools.Method(typeof(scrController), "CheckForSpecialInputKeysOrPause"), prefix: new HarmonyMethod(typeof(HitKeys), nameof(Prefix)));

    static bool Prefix(scrController __instance, ref bool __result)
    {
        __result = __instance.paused || RDInput.cancelPressed || AnyDown(NeverHit) || (__instance.CLSMode && AnyDown(LevelSelect));
        return false;
    }

    static bool AnyDown(KeyCode[] keys)
    {
        foreach (var k in keys) if (Input.GetKeyDown(k)) return true;
        return false;
    }
}

/// <summary>
/// In the editor, Space starts play as P does, and Shift+Space makes the 360° tile that Space alone made in 1.8.0.
/// </summary>
public static class SpacePlays
{
    internal static void Patch(Harmony h) =>
        h.Patch(AccessTools.Method(typeof(scnEditor), "Update"), transpiler: new HarmonyMethod(typeof(SpacePlays), nameof(Transpiler)));

    static bool Shift => Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

    /// <summary>Replaces the editor's GetKeyDown(P), which calls Play.</summary>
    public static bool PlayKeyDown(KeyCode key) => Input.GetKeyDown(key) || (Input.GetKeyDown(KeyCode.Space) && !Shift);

    /// <summary>Replaces the editor's GetKeyDown(Space), which makes a 360° tile.</summary>
    public static bool SpinKeyDown(KeyCode key) => Input.GetKeyDown(key) && Shift;

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var getKeyDown = AccessTools.Method(typeof(Input), nameof(Input.GetKeyDown), new[] { typeof(KeyCode) });
        int[] Sites(KeyCode key) => Enumerable.Range(0, code.Count - 1)
            .Where(i => code[i].LoadsConstant((long)key) && code[i + 1].Calls(getKeyDown)).ToArray();
        var play = Sites(KeyCode.P);
        var spin = Sites(KeyCode.Space);
        if (play.Length != 1 || spin.Length != 1)
        {
            LegacyPatcher.Log?.Warn($"LegacyPatcher: this editor isn't 1.8.0's ({play.Length} P and {spin.Length} Space key checks); keys unchanged");
            return code;
        }
        code[play[0] + 1].operand = AccessTools.Method(typeof(SpacePlays), nameof(PlayKeyDown));
        code[spin[0] + 1].operand = AccessTools.Method(typeof(SpacePlays), nameof(SpinKeyDown));
        LegacyPatcher.Log?.Info("LegacyPatcher: Space plays, Shift+Space makes a 360° tile");
        return code;
    }
}

/// <summary>
/// 1.8.0 keeps a planet color change in memory and writes the save only on quit or when the pause menu closes, so a
/// color picked in level select was lost if the game was closed any other way. It is saved at once, as later versions do.
/// </summary>
public static class SaveColors
{
    internal static void Patch(Harmony h) =>
        h.Patch(AccessTools.Method(typeof(Persistence), nameof(Persistence.SetPlayerColor)), postfix: new HarmonyMethod(typeof(SaveColors), nameof(Postfix)));

    static void Postfix() => Persistence.Save();
}

/// <summary>
/// 1.8.0's editor remembers which of several overlapping objects a click picked, and on mouse down reads that index
/// from the objects under the cursor without checking it: after picking the second of two overlapping objects, a click
/// where only one lies threw IndexOutOfRangeException and selected nothing. The index starts over instead.
/// </summary>
public static class EditorClick
{
    static readonly AccessTools.FieldRef<scnEditor, int> Index = AccessTools.FieldRefAccess<scnEditor, int>("selectedObjectIndexOfBunch");
    static readonly Func<scnEditor, GameObject[]?> AtMouse =
        AccessTools.MethodDelegate<Func<scnEditor, GameObject[]?>>(AccessTools.Method(typeof(scnEditor), "ObjectsAtMouse"));

    internal static void Patch(Harmony h) =>
        h.Patch(AccessTools.Method(typeof(scnEditor), "SmartObjectSelect"), prefix: new HarmonyMethod(typeof(EditorClick), nameof(Prefix)));

    static void Prefix(scnEditor __instance, bool dontIncrement)
    {
        if (!dontIncrement) return; // the incrementing path checks the index itself
        var objects = AtMouse(__instance);
        if (objects != null && Index(__instance) >= objects.Length) Index(__instance) = 0;
    }
}

/// <summary>
/// After a death in the editor, play restarts from the tile it started on (or the last checkpoint after it), through
/// the editor's own Play. 1.8.0 restarted from the last checkpoint or tile 0 and skipped Play's setup (tiles moved
/// during play stayed moved, the controller kept the old tile), which left the player stuck until they left play.
/// </summary>
public static class RestartFromStart
{
    internal static void Patch(Harmony h) =>
        h.Patch(AccessTools.Method(typeof(scrController), "Fail2_Update"), prefix: new HarmonyMethod(typeof(RestartFromStart), nameof(Prefix)));

    /// <summary>The tile to replay from: the last checkpoint after <paramref name="start"/> up to the death tile, else start.</summary>
    public static int RestartFloor(int start, int death, System.Func<int, bool> isCheckpoint)
    {
        for (int i = death; i > start; i--)
            if (isCheckpoint(i)) return i;
        return start;
    }

    // Outside the editor, the game's own restart runs.
    static bool Prefix(scrController __instance)
    {
        var editor = scnEditor.instance;
        if (editor == null) return true;
        if (!__instance.ValidInputWasTriggered()) return false;
        var floors = scrLevelMaker.instance.listFloors;
        int start = Mathf.Clamp(editor.selectedFloorCached, 0, floors.Count - 1);
        int death = __instance.currFloor != null ? Mathf.Clamp(__instance.currFloor.seqID, 0, floors.Count - 1) : start;
        int from = RestartFloor(start, death, i => floors[i].GetComponent<ffxCheckpoint>() != null);
        // As Space in the editor does. Its RemakePath puts tiles back where the level has them: the rewind kills the
        // tile tweens of move-track and appear/disappear events mid-way, and without it each restart moved and hid
        // more tiles. Paused first, as in edit mode: unpaused, the editor's UpdateIconSprite skips the twirl arrows'
        // colour and placement and the icon outlines' colour, which showed grey arrows in the swirls and white outlines.
        __instance.ClearMisses();
        __instance.paused = true;
        editor.selectedFloor = floors[from];
        editor.Play();
        editor.selectedFloorCached = start; // leaving play still selects the tile play started on
        return false;
    }
}
