using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Njord.Core;
using UnityEngine;

namespace Njord.Patches
{
    // 2.2.0 tames on deck. Bound in NjordPatchCaller (BindRune -> harmony.PatchAll(type)). Each class is self-contained and
    // fails open: an exception in a prefix lets vanilla run.

    /// <summary>
    /// The board / ashore hint on a tame's hover text. Character.GetHoverText delegates to Tameable.GetHoverText
    /// (decompile 1.0.32 Character.cs:3861-3869), which builds the tame's lines (Tameable.cs:121-147); one more line is
    /// appended for a tamed creature while Tames_Enable is on.
    /// </summary>
    [HarmonyPatch(typeof(Tameable), nameof(Tameable.GetHoverText))]
    public static class Njord_Tameable_GetHoverText_Board
    {
        private static void Postfix(Tameable __instance, ref string __result)
        {
            try
            {
                if (!NjordTames.Enabled || __instance == null || string.IsNullOrEmpty(__result) || !__instance.IsTamed())
                    return;

                Character c = __instance.GetComponent<Character>();
                if (c == null || c.IsPlayer())
                    return;

                string key = NjordTames.KeyText();
                string line;
                if (NjordTames.IsMarked(c))
                    line = NjordText.L("njord_tame_hint_marked", Key(key));
                else
                    line = NjordText.L(NjordTameDeck.ShipUnder(c) != null ? "njord_tame_hint_ashore" : "njord_tame_hint_board", Key(key));

                __result += "\n" + line;
            }
            catch { }
        }

        // The same yellow key the vanilla lines use (Tameable.cs:134: "[<color=yellow><b>$KEY_Use</b></color>]"); the
        // tokens carry the brackets themselves ("[$1] Take aboard").
        private static string Key(string k) => "<color=yellow><b>" + k + "</b></color>";
    }

    /// <summary>
    /// Stay on deck: a tame that stands on a deck and has no follow target skips its AI for the frame. Not trying to move,
    /// it is held at its ship-local spot by vanilla's Character.ApplyGroundForce (Character.cs:1939-1988), so it rides the
    /// boat instead of walking back toward its world-fixed patrol point (BaseAI.SetPatrolPoint, BaseAI.cs:271-282).
    /// MonsterAI and AnimalAI both override BaseAI.UpdateAI(float) and return bool (MonsterAI.cs:347, AnimalAI.cs:31);
    /// __result = true is what they return after running as owner.
    /// </summary>
    [HarmonyPatch]
    public static class Njord_TameDeck_UpdateAI
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            MethodBase m = AccessTools.Method(typeof(MonsterAI), nameof(MonsterAI.UpdateAI), new[] { typeof(float) });
            if (m != null) yield return m;
            MethodBase a = AccessTools.Method(typeof(AnimalAI), nameof(AnimalAI.UpdateAI), new[] { typeof(float) });
            if (a != null) yield return a;
        }

        private static bool Prefix(BaseAI __instance, ref bool __result)
        {
            try
            {
                if (NjordTameDeck.HoldStill(__instance))
                {
                    __result = true;
                    return false;
                }
            }
            catch { }
            return true;
        }
    }

    /// <summary>
    /// Follow on deck: BaseAI.MoveTo (protected, BaseAI.cs:969-1022; every walk the AI makes - Follow 425-437, random
    /// moves, flee - goes through it) is refused for a tame on a deck when the goal is not over that deck. Refused the way
    /// vanilla refuses a goal it has no path to: StopMoving and return true (BaseAI.cs:987-991), so a random wander picks a
    /// new target instead of pressing at the rail.
    /// </summary>
    [HarmonyPatch(typeof(BaseAI), "MoveTo", new[] { typeof(float), typeof(Vector3), typeof(float), typeof(bool) })]
    public static class Njord_TameDeck_MoveTo
    {
        private static bool Prefix(BaseAI __instance, Vector3 point, ref bool __result)
        {
            try
            {
                if (NjordTameDeck.RefuseGoal(__instance, point))
                {
                    __result = true;
                    return false;
                }
            }
            catch { }
            return true;
        }
    }

    /// <summary>No tame jumps off a deck: Character.Jump (public, Character.cs:3242) is skipped for a tame standing on one.
    /// The AI's own jumps come from BaseAI.MoveTowards over obstacles (BaseAI.cs:885, 895), which on a deck is the rail.
    /// Players are never touched.</summary>
    [HarmonyPatch(typeof(Character), nameof(Character.Jump))]
    public static class Njord_TameDeck_Jump
    {
        private static bool Prefix(Character __instance)
        {
            try
            {
                return !NjordTameDeck.RefuseJump(__instance);
            }
            catch
            {
                return true;
            }
        }
    }
}
