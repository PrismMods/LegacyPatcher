using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace LegacyPatcher;

/// <summary>
/// Async input, macOS: each key press is judged at the moment it happened, and every press is a hit at once.
/// 1.8.0 reads keys once a frame, counts at most one press a frame (outside the level "XO") and makes at most one hit a
/// frame, so presses were judged late, two in a frame became one, and fast streams fell behind.
/// Presses come from a listen-only macOS event tap, which needs Input Monitoring permission for the game; without it
/// the game's own input stays. Mouse and controller buttons keep the game's own, once-a-frame input.
/// </summary>
public static class AsyncInput
{
    internal static void Patch(Harmony h)
    {
        if (Application.platform != RuntimePlatform.OSXPlayer) return;
        if (!Tap.Start()) return;
        h.Patch(AccessTools.Method(typeof(scrConductor), "Update"), postfix: new HarmonyMethod(typeof(AsyncInput), nameof(SampleSong)));
        h.Patch(AccessTools.Method(typeof(scrController), "PlayerControl_Update"), prefix: new HarmonyMethod(typeof(AsyncInput), nameof(HitPresses)));
        h.Patch(AccessTools.Method(typeof(scrController), "CountValidKeysPressed"), postfix: new HarmonyMethod(typeof(AsyncInput), nameof(OnlyButtons)));
        LegacyPatcher.Log?.Info("LegacyPatcher: async input on (key presses judged when they happen)");
    }

    // The song position the conductor computed this frame, and when.
    static double _songPos;
    static long _songAt;

    static void SampleSong(scrConductor __instance)
    {
        // The song position is the clock at the time it refers to: the smooth clock's, else the frame's start, which
        // 1.8.0's own clock moves by (Time.unscaledTime).
        _songAt = SmoothClock.On ? SmoothClock.FrameTicks
            : Stopwatch.GetTimestamp() - (long)((Time.realtimeSinceStartup - Time.unscaledTime) * Stopwatch.Frequency);
        _songPos = __instance.songposition_minusi;
    }

    /// <summary>The song position at <paramref name="at"/> (Stopwatch ticks), from the conductor's last sample.</summary>
    public static double SongPosAt(long at, double songPos, long songAt, float pitch) =>
        songPos + (at - songAt) / (double)Stopwatch.Frequency * pitch;

    /// <summary>scrPlanet.Update_RefreshAngles' angle, for a given song position.</summary>
    public static double AngleAt(double songPos, double snappedLastAngle, double lastHit, double crotchet, double speed, bool cw) =>
        snappedLastAngle + (songPos - lastHit) / crotchet * 3.1415927410125732 * speed * (cw ? 1 : -1);

    static readonly AccessTools.FieldRef<scrPlanet, double> SnappedLastAngle = AccessTools.FieldRefAccess<scrPlanet, double>("snappedLastAngle");
    static readonly AccessTools.FieldRef<scrController, bool> BenchmarkMode = AccessTools.FieldRefAccess<scrController, bool>("benchmarkMode");
    static readonly AccessTools.FieldRef<scrController, scrDpadInputChecker> DpadChecker = AccessTools.FieldRefAccess<scrController, scrDpadInputChecker>("dpadInputChecker");
    static readonly List<long> _presses = new();

    /// <summary>3.4.0's hit keys instead of 1.8.0's (<see cref="Settings.MoreHitKeys"/>).</summary>
    internal static volatile bool MoreKeys;

    // Before the frame's own input: one hit per key press since the last frame, each at its press's angle. The game's
    // own checks for a hit, as in PlayerControl_Update; the game then still checks for a fail after them.
    static void HitPresses(scrController __instance)
    {
        Tap.Playing();
        Tap.InLevelSelect = __instance.CLSMode;
        Tap.Take(_presses);
        if (_presses.Count == 0) return;
        if (!Application.isFocused) { _presses.Clear(); return; }
        var cond = scrConductor.instance;
        foreach (var at in _presses)
        {
            if (__instance.paused || GCS.d_stationary || GCS.d_freeroam || (RDC.auto && scrController.isGameWorld) || BenchmarkMode(__instance)) break;
            if ((scrController.States)__instance.GetState() != scrController.States.PlayerControl) break;
            if (!HitAt(__instance, cond, at)) break;
            // Landing on a midspin queues one more hit (keyBufferCount), which 1.8.0 plays on the next frame after it
            // refreshes the angles. Left to this frame's own input it would be judged at a stale angle, a miss; so the
            // midspin is passed here, at the press's time.
            for (int spins = 0; __instance.keyBufferCount > 0 && spins < 8; spins++)
            {
                __instance.keyBufferCount--;
                if (!HitAt(__instance, cond, at)) break;
            }
            Count(at);
        }
        _presses.Clear();
    }

    // One hit with the chosen planet at its angle at time `at`; false at the level's last tile.
    static bool HitAt(scrController c, scrConductor cond, long at)
    {
        var planet = c.chosenplanet;
        if (scrController.isGameWorld && planet.currfloor.seqID >= scrLevelMaker.instance.listFloors.Count - 1) return false;
        planet.angle = AngleAt(SongPosAt(at, _songPos, _songAt, cond.song.pitch), SnappedLastAngle(planet), cond.lastHit,
            cond.crotchet, c.speed, c.isCW);
        c.Hit();
        return true;
    }

    // In the log every 200 presses: how much earlier than the frame each press was judged, as a check.
    static int _hits;
    static long _earlier, _maxEarlier;

    static void Count(long at)
    {
        var d = Stopwatch.GetTimestamp() - at;
        _earlier += d;
        if (d > _maxEarlier) _maxEarlier = d;
        if (++_hits % 200 != 0) return;
        double Ms(long t) => t * 1000.0 / Stopwatch.Frequency;
        LegacyPatcher.Log?.Info($"LegacyPatcher: async input, {_hits} presses; judged {Ms(_earlier / 200):F1} ms (at most {Ms(_maxEarlier):F1} ms) before their frame");
        _earlier = _maxEarlier = 0;
    }

    // The game's own count (at most one, outside "XO"), without the keyboard: those presses are hit above. Unless the
    // event tap stopped: then the keyboard is the game's again.
    static void OnlyButtons(scrController __instance, ref int __result)
    {
        if (!Tap.Ok) return;
        int n = 0;
        for (var k = KeyCode.Mouse0; k <= KeyCode.Joystick8Button19; k++)
            if (Input.GetKeyDown(k)) n++;
        if (DpadChecker(__instance) is { } pad && pad.anyDirDown) n++;
        __result = Math.Min(n, __result);
    }

    /// <summary>A listen-only CGEventTap on its own thread, queueing the time of each key press during play.</summary>
    static class Tap
    {
        const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
        const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
        delegate IntPtr Callback(IntPtr proxy, uint type, IntPtr evt, IntPtr info);
        [DllImport(CG)] static extern bool CGPreflightListenEventAccess();
        [DllImport(CG)] static extern bool CGRequestListenEventAccess();
        [DllImport(CG)] static extern IntPtr CGEventTapCreate(uint tap, uint place, uint options, ulong mask, Callback callback, IntPtr info);
        [DllImport(CG)] static extern void CGEventTapEnable(IntPtr tap, bool enable);
        [DllImport(CG)] static extern long CGEventGetIntegerValueField(IntPtr evt, uint field);
        [DllImport(CG)] static extern ulong CGEventGetFlags(IntPtr evt);
        [DllImport(CF)] static extern IntPtr CFMachPortCreateRunLoopSource(IntPtr allocator, IntPtr port, IntPtr order);
        [DllImport(CF)] static extern IntPtr CFRunLoopGetCurrent();
        [DllImport(CF)] static extern void CFRunLoopAddSource(IntPtr loop, IntPtr source, IntPtr mode);
        [DllImport(CF)] static extern void CFRunLoopRun();
        [DllImport("/usr/lib/libSystem.dylib")] static extern IntPtr dlopen(string path, int mode);
        [DllImport("/usr/lib/libSystem.dylib")] static extern IntPtr dlsym(IntPtr handle, string name);

        const uint KeyDown = 10, FlagsChanged = 12, DisabledByTimeout = 0xFFFFFFFE, DisabledByUser = 0xFFFFFFFF;
        const uint FieldAutorepeat = 8, FieldKeycode = 9;

        // Keys 1.8.0 never takes as a hit (scrController.CheckForSpecialInputKeysOrPause, and Escape for pause), as
        // macOS key codes: Escape, Tab, `, [, ], 0-7, End, F1-F12, F13/F14 for Print Screen/Scroll Lock, Option.
        static readonly HashSet<long> NotHits18 = new() { 53, 48, 50, 33, 30, 29, 18, 19, 20, 21, 23, 22, 26, 119,
            122, 120, 99, 118, 96, 97, 98, 100, 101, 109, 103, 111, 105, 107, 58, 61 };

        // 3.4.0's async keyboard skips Print Screen, F12 and Command (Super); and Escape pauses.
        static readonly HashSet<long> NotHits34 = new() { 53, 105, 111, 55, 54 };

        // In level select these move instead: Up, Down, R, Delete (forward delete).
        static readonly HashSet<long> LevelSelectKeys = new() { 126, 125, 15, 117 };
        internal static volatile bool InLevelSelect;

        // Modifier keys by key code: their own bit in the event's flags.
        static readonly Dictionary<long, ulong> Modifiers = new()
        {
            [56] = 0x2, [60] = 0x4,          // left, right Shift
            [59] = 0x1, [62] = 0x2000,       // left, right Control
            [55] = 0x8, [54] = 0x10,         // left, right Command
            [58] = 0x20, [61] = 0x40,        // left, right Option
        };

        static readonly object Lock = new();
        static readonly List<long> Queue = new();
        static Callback? _callback; // kept alive: the tap calls it
        static IntPtr _tap;
        static bool _started;
        static volatile bool _ok;
        internal static bool Ok => _ok;
        static long _lastPlay; // Stopwatch ticks of the last frame in play; presses count only during play

        /// <summary>Marks a frame in play. On the first one of a run, drops presses left from just before it.</summary>
        internal static void Playing()
        {
            var now = Stopwatch.GetTimestamp();
            if (now - Interlocked.Exchange(ref _lastPlay, now) > Stopwatch.Frequency / 4) lock (Lock) Queue.Clear();
        }

        internal static void Take(List<long> into)
        {
            lock (Lock) { into.AddRange(Queue); Queue.Clear(); }
        }

        internal static bool Start()
        {
            if (_started) return _ok;
            _started = true;
            if (!CGPreflightListenEventAccess())
            {
                CGRequestListenEventAccess(); // macOS asks the player once
                LegacyPatcher.Log?.Warn("LegacyPatcher: async input needs Input Monitoring for ADOFAI (System Settings > Privacy & Security > " +
                    "Input Monitoring), then a restart of the game; the game's own input stays until then");
                return false;
            }
            var ready = new ManualResetEvent(false);
            var thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "LegacyPatcher async input" };
            thread.Start();
            ready.WaitOne(2000);
            if (!_ok) LegacyPatcher.Log?.Warn("LegacyPatcher: async input could not listen to the keyboard; the game's own input stays");
            return _ok;
        }

        static void Run(ManualResetEvent ready)
        {
            try
            {
                _callback = OnEvent;
                // Session tap, at the head, listen only: key down and modifier changes.
                _tap = CGEventTapCreate(1, 0, 1, (1UL << (int)KeyDown) | (1UL << (int)FlagsChanged), _callback, IntPtr.Zero);
                if (_tap == IntPtr.Zero) { ready.Set(); return; }
                var mode = Marshal.ReadIntPtr(dlsym(dlopen(CF, 1), "kCFRunLoopCommonModes"));
                CFRunLoopAddSource(CFRunLoopGetCurrent(), CFMachPortCreateRunLoopSource(IntPtr.Zero, _tap, IntPtr.Zero), mode);
                CGEventTapEnable(_tap, true);
                _ok = true;
                ready.Set();
                CFRunLoopRun();
                Stopped(null);
            }
            catch (ThreadAbortException) { _ok = false; } // the game quitting
            catch (Exception e) { Stopped(e); }
            finally { ready.Set(); }
        }

        static void Stopped(Exception? e)
        {
            var was = _ok;
            _ok = false;
            if (was) LegacyPatcher.Log?.Warn("LegacyPatcher: async input stopped; the game's own keyboard input is back" +
                (e != null ? $" ({e.GetType().Name}: {e.Message})" : ""));
            else if (e != null) LegacyPatcher.Log?.Warn($"LegacyPatcher: async input could not start ({e.GetType().Name}: {e.Message})");
        }

        static IntPtr OnEvent(IntPtr proxy, uint type, IntPtr evt, IntPtr info)
        {
            try
            {
                var now = Stopwatch.GetTimestamp();
                if (type == DisabledByTimeout || type == DisabledByUser) { CGEventTapEnable(_tap, true); return evt; }
                if (now - Interlocked.Read(ref _lastPlay) > Stopwatch.Frequency / 4) return evt; // not playing
                var key = CGEventGetIntegerValueField(evt, FieldKeycode);
                if ((MoreKeys ? NotHits34 : NotHits18).Contains(key) || (InLevelSelect && LevelSelectKeys.Contains(key))) return evt;
                bool press = type == KeyDown
                    ? CGEventGetIntegerValueField(evt, FieldAutorepeat) == 0
                    : Modifiers.TryGetValue(key, out var bit) && (CGEventGetFlags(evt) & bit) != 0;
                if (press) lock (Lock) Queue.Add(now);
            }
            catch { } // never throw into CoreGraphics
            return evt;
        }
    }
}
