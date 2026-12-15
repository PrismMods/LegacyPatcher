using System.Collections.Generic;
using System.Linq;
using Celestine;
using HarmonyLib;
using UnityEngine;

namespace LegacyPatcher;

/// <summary>
/// Fixes for old ADOFAI versions, one class per fix. Today: ADOFAI 1.8.0's level editor, made to behave like the
/// current one (<see cref="SpacePlays"/>, <see cref="RestartFromStart"/>), and its play judged at each key press
/// (<see cref="AsyncInput"/>).
/// </summary>
public class LegacyPatcher : Mod
{
    internal static ILog? Log;
    ModContext _ctx = null!;

    public override bool CanToggle => true;

    public override void OnLoad(ModContext ctx)
    {
        _ctx = ctx;
        Log = ctx.Log;
        Patch();
    }

    // Celestine unpatches on disable, so enabling patches again.
    public override void OnEnable() => Patch();

    void Patch()
    {
        SpacePlays.Patch(_ctx.Harmony);
        RestartFromStart.Patch(_ctx.Harmony);
        AsyncInput.Patch(_ctx.Harmony);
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
        // The game's own restart, from the right tile, plus the one line scnEditor.Play has and it lacks: without
        // currentSeqID = 0 it got stuck. Not scnEditor.Play itself: its RemakePath turned the icon outlines on and off.
        foreach (var f in floors) { f.bottomglow.enabled = false; f.topglow.enabled = false; }
        __instance.ClearMisses();
        __instance.currentSeqID = 0;
        editor.customLevel.Play(from);
        return false;
    }
}
