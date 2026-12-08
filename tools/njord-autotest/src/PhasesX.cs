// NjordAutoTest phase X (2.2.0): capsize recovery. A Karve flipped at sea panics for Capsize_PanicSeconds, takes vanilla's
// upside-down damage meanwhile, then Njord rights her keeping her heading. Single player: this machine is the server AND the
// hull's owner, so the server's watch (Core/NjordCapsize.cs Tick) and the owner's right both run here.
using System;
using System.Collections;
using System.Linq;
using Njord.Core;
using UnityEngine;

namespace NjordAutoTest
{
    public partial class AutoTest
    {
        static float UpY(Ship s) => s != null ? s.transform.up.y : 1f;

        static float Hull(Ship s)
        {
            WearNTear w = s.GetComponent<WearNTear>();
            ZDO z = s.GetComponent<ZNetView>().GetZDO();
            return z != null ? z.GetFloat(ZDOVars.s_health, w.m_health) : w.m_health;
        }

        static Vector3 FlatFwd(Ship s)
        {
            Vector3 f = s.transform.forward; f.y = 0f;
            return f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
        }

        /// <summary>Turns her keel to the sky: 180 degrees about her own bow, written to the rigidbody (a transform write on a
        /// non-kinematic body is undone, libs-Tools HEADLESS-AND-EMPTY-SERVER-FACTS.md section 4).</summary>
        static void Flip(Ship s)
        {
            Quaternion r = Quaternion.AngleAxis(180f, s.transform.forward) * s.m_body.rotation;
            s.m_body.linearVelocity = Vector3.zero;
            s.m_body.angularVelocity = Vector3.zero;
            s.m_body.rotation = r;
            s.transform.rotation = r;
            Physics.SyncTransforms();
        }

        IEnumerator PhaseX()
        {
            if (!HaveWater) { Result("NOTA", "capsize", "no water found in phase W"); yield break; }
            Daylight();
            yield return PlaceAt(Shore, Fwd);

            bool autoWas = NjordConfig.Capsize_AutoRight.Value;
            float panicWas = NjordConfig.Capsize_PanicSeconds.Value;
            bool blockWas = NjordConfig.Capsize_BlockUpsideDamage.Value;
            NjordConfig.Capsize_AutoRight.Value = true;
            NjordConfig.Capsize_PanicSeconds.Value = 3.5f;
            NjordConfig.Capsize_BlockUpsideDamage.Value = false;

            Ship karve = SpawnShip("Karve", 0f, 8f, true);
            Check(karve != null, "a Karve at sea", karve != null ? V(karve.transform.position) : "no Karve prefab");
            if (karve == null) { Restore(); yield break; }
            yield return Sec(6f);

            // The player treads water 12 m off her beam: inside the 30 m the capsize news is shown within.
            Player p = Player.m_localPlayer;
            {
                Vector3 near = karve.transform.position + Right * 12f;
                near.y = ZoneSystem.instance.m_waterLevel;
                p.transform.position = near; p.m_body.position = near; p.m_body.linearVelocity = Vector3.zero;
                Face(karve.transform.position - near);
            }
            yield return Sec(2f);
            ZDOID id = karve.GetComponent<ZNetView>().GetZDO().m_uid;
            Result("INFO", "the Karve at rest", $"up {UpY(karve):0.00}, hull {Hull(karve):0}, owner {karve.GetComponent<ZNetView>().GetZDO().GetOwner()} (this session {ZDOMan.GetSessionID()}), player {Vector3.Distance(p.transform.position, karve.transform.position):0} m off");

            // ---------------------------------------------------------------- 1 + 2: the panic, the damage, the right
            Vector3 yawBefore = FlatFwd(karve);
            float hpBefore = Hull(karve);
            int msgMark = MessageMark();
            Flip(karve);
            float t0 = Time.realtimeSinceStartup;
            Result("INFO", "flipped", $"up {UpY(karve):0.00} straight after the flip");

            yield return WaitFor(() => Time.realtimeSinceStartup - t0 >= 3f, 4f);
            float upAt3 = UpY(karve);
            Check(upAt3 < NjordCapsize.CapsizedUpY, "still capsized at 3.0 s (the panic)", $"up {upAt3:0.00} at {Time.realtimeSinceStartup - t0:0.0} s (Capsize_PanicSeconds 3.5)");

            yield return WaitFor(() => UpY(karve) > 0.9f, Mathf.Max(0.1f, 5.5f - (Time.realtimeSinceStartup - t0)));
            float rightedAt = Time.realtimeSinceStartup - t0;
            Check(waitOk, "upright by 5.5 s", waitOk ? $"up {UpY(karve):0.00} at {rightedAt:0.0} s" : $"up {UpY(karve):0.00} still at {rightedAt:0.0} s");
            float hpAfter = Hull(karve);
            if (waitOk)
            {
                float yawErr = Vector3.Angle(yawBefore, FlatFwd(karve));
                Check(yawErr < 10f, "she keeps her heading", $"{yawErr:0.0} degrees off the heading she had before the flip");
                Vector3 c = karve.transform.position + Vector3.up * 2f;
                yield return CamShot("capsize-righted", OpenEye(c, OpenDir(c), 20f, 6f), c);
            }
            Check(hpAfter < hpBefore - 1f, "vanilla's upside-down damage hit during the panic",
                $"hull {hpBefore:0} -> {hpAfter:0} (Capsize_BlockUpsideDamage false; vanilla 20 blunt a second while up.y < 0)");

            yield return WaitFor(() => MessagesSince(msgMark).Any(m => m == NjordText.L("njord_capsize_righted")), 3f);
            var said = MessagesSince(msgMark);
            Check(said.Contains(NjordText.L("njord_capsize_over")), "the server said she capsized", said.Count == 0 ? "no centre messages" : string.Join(" | ", said));
            Check(said.Contains(NjordText.L("njord_capsize_righted")), "the server said she is righted", said.Count == 0 ? "no centre messages" : string.Join(" | ", said));

            // ---------------------------------------------------------------- 3: Capsize_BlockUpsideDamage on
            yield return Sec(3f);
            NjordConfig.Capsize_BlockUpsideDamage.Value = true;
            hpBefore = Hull(karve);
            Flip(karve);
            t0 = Time.realtimeSinceStartup;
            yield return WaitFor(() => Time.realtimeSinceStartup - t0 >= 3f, 4f);
            hpAfter = Hull(karve);
            Check(Mathf.Abs(hpAfter - hpBefore) < 0.01f && UpY(karve) < NjordCapsize.CapsizedUpY, "Capsize_BlockUpsideDamage: no damage upside down",
                $"hull {hpBefore:0.0} -> {hpAfter:0.0} after 3 s, up {UpY(karve):0.00}");
            yield return WaitFor(() => UpY(karve) > 0.9f, 4f);
            Result(waitOk ? "INFO" : "WARN", "righted again", $"up {UpY(karve):0.00} at {Time.realtimeSinceStartup - t0:0.0} s");

            // ---------------------------------------------------------------- 4: Capsize_AutoRight off
            // BlockUpsideDamage stays ON through 4 and 5: 10 s or more keel-up at 20 a second could sink a Karve mid-check.
            yield return Sec(3f);
            NjordConfig.Capsize_AutoRight.Value = false;
            Flip(karve);
            t0 = Time.realtimeSinceStartup;
            yield return WaitFor(() => Time.realtimeSinceStartup - t0 >= 8f, 9f);
            Check(UpY(karve) < NjordCapsize.CapsizedUpY, "Capsize_AutoRight off: she stays capsized", $"up {UpY(karve):0.00} after {Time.realtimeSinceStartup - t0:0.0} s");

            // ---------------------------------------------------------------- 5: the sender check (AutoRight still off, so only
            // the calls below can right her). The handler is called directly, as ZRoutedRpc.HandleRoutedRPC would with the
            // packet's claimed sender. A forged packet on the wire is the two-party rig's job.
            if (UpY(karve) < NjordCapsize.CapsizedUpY)
            {
                long forged = ZDOMan.GetSessionID() ^ 0x5A5A5A5AL;
                NjordCapsize.RPC_RightShip(forged, id);
                yield return Sec(1f);
                Check(UpY(karve) < NjordCapsize.CapsizedUpY, "an order from a sender that is not the server is ignored", $"sender {forged}: up {UpY(karve):0.00} 1 s later");

                NjordCapsize.RPC_RightShip(ZDOMan.GetSessionID(), id);
                yield return Sec(1f);
                Check(UpY(karve) > 0.9f, "the same order from the server is carried out (control)", $"sender {ZDOMan.GetSessionID()}: up {UpY(karve):0.00} 1 s later");

                // An order for an upright hull does nothing (the owner looks at her own instance first).
                Vector3 before = karve.m_body.position;
                NjordCapsize.RPC_RightShip(ZDOMan.GetSessionID(), id);
                yield return null;
                Check(karve.m_body.position.y - before.y < 0.5f, "an order for an upright hull does nothing", $"rose {karve.m_body.position.y - before.y:0.00} m (a right lifts 0.75 m)");
            }
            else
                Result("NOTA", "sender check", "she was not capsized after check 4, so a refused order could not be told from a no-op");

            Restore();
            if (ZNetScene.instance != null) ZNetScene.instance.Destroy(karve.gameObject);
            yield return Sec(1f);

            void Restore()
            {
                NjordConfig.Capsize_AutoRight.Value = autoWas;
                NjordConfig.Capsize_PanicSeconds.Value = panicWas;
                NjordConfig.Capsize_BlockUpsideDamage.Value = blockWas;
            }
        }
    }
}
