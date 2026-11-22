// NjordAutoTest: the Njord readout (the HUD panel) must not outlive the helm it reads.
using System;
using System.Collections;
using Njord;
using UnityEngine;

namespace NjordAutoTest
{
    public partial class AutoTest
    {
        // ------------------------------------------------------------------------------------------ H

        /// <summary>
        /// The long-standing "the Njord panel gets stuck on" bug (owner, 2026-11-22: mostly when your boat is destroyed).
        /// Vanilla's Player.StopDoodadControl calls ShipControlls.OnUseStop only while the controller IsValid(), and a destroyed
        /// ShipControlls is not, so Njord's release never ran; the cached ShouldShowHud was only recomputed by a control event or
        /// a ship's physics tick, and with no ship left ticking nothing ever turned it off.
        ///
        /// Runs FIRST (before phase S), while this world holds no other boat: another ship ticking would recompute the gate and
        /// hide the fault, which is also why the bug showed up only "mostly" in play. The boat is destroyed the way a broken hull
        /// is, through WearNTear.Destroy, and nothing else is told.
        /// </summary>
        IEnumerator PhaseH()
        {
            if (!HaveWater) { Result("NOTA", "readout and a destroyed boat", "no water found in phase W"); yield break; }
            Daylight();
            yield return PlaceAt(Shore, Fwd);

            Ship boat = SpawnShip("VikingShip", -20f, 16f, true);
            ShipControlls sc = boat != null ? boat.GetComponentInChildren<ShipControlls>(true) : null;
            WearNTear wear = boat != null ? boat.GetComponent<WearNTear>() : null;
            if (boat == null || sc == null || wear == null)
            {
                Result("FAIL", "readout and a destroyed boat: the boat", $"boat {(boat != null)}, helm {(sc != null)}, WearNTear {(wear != null)}");
                yield break;
            }
            Check(UnityEngine.Object.FindObjectsByType<Ship>(FindObjectsSortMode.None).Length == 1, "no other boat in the world for this check",
                $"{UnityEngine.Object.FindObjectsByType<Ship>(FindObjectsSortMode.None).Length} ship(s)");
            yield return Sec(3f);

            // The helm, the way vanilla's RPC_RequestRespons grants it: Player.StartDoodadControl (Njord binds the helm in its postfix).
            Player p = Player.m_localPlayer;
            p.SetGhostMode(false);
            Vector3 stand = sc.transform.position + Vector3.up * 0.3f;
            p.transform.position = stand; p.m_body.position = stand; p.m_body.linearVelocity = Vector3.zero;
            p.StartDoodadControl(sc);
            yield return Sec(1f);
            bool onAtHelm = Njord_ShipControlTracker.ShouldShowHud;
            Check(onAtHelm, "the readout is on at the helm", $"ShouldShowHud {onAtHelm}, helmsman bound {Njord_ShipControlTracker.GetControllerForShip(boat) == p.GetPlayerID()}");

            // Her hull breaks.
            wear.Destroy();
            yield return Sec(3f);
            bool boatGone = boat == null;   // Unity null: the GameObject is destroyed
            bool stillOn = Njord_ShipControlTracker.ShouldShowHud;
            Check(boatGone && !stillOn, "the readout goes when her boat is destroyed",
                $"boat destroyed {boatGone}, readout still on {stillOn}, ships left {UnityEngine.Object.FindObjectsByType<Ship>(FindObjectsSortMode.None).Length}");

            if (p.GetDoodadController() != null) p.StopDoodadControl();
            p.SetGhostMode(true);
            yield return Sec(1f);
        }
    }
}
