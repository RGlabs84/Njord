using System.Text;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// Player-given vessel names. The name lives on the ship's ZDO, so it persists with the
    /// world and replicates to every client that can see the boat. Writes are funnelled to
    /// the ZDO owner over an RPC — Njord never grabs ownership just to rename a hull, which
    /// would wrench physics authority away from whoever is actually sailing her.
    /// </summary>
    public static class NjordShipName
    {
        public const string ZdoKey  = "NjordShipName";
        public const string RpcName = "Njord_SetShipName";

        public const int MaxLength = 24;

        // ─────────────────────────────────────────────────────────────
        // REGISTRATION
        // ─────────────────────────────────────────────────────────────

        public static void RegisterRpc(Ship ship)
        {
            if (ship == null)
                return;

            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid())
                return;

            try
            {
                // ZNetView.Register throws on a duplicate name; a second Start() on the same
                // view is harmless, so swallow it rather than losing the rest of the patch.
                nview.Register<string>(RpcName, (sender, name) => RPC_SetShipName(nview, name));
            }
            catch (System.Exception)
            {
                // Already registered for this view — nothing to do.
            }
        }

        private static void RPC_SetShipName(ZNetView nview, string name)
        {
            if (nview == null || !nview.IsValid() || !nview.IsOwner())
                return;

            ZDO zdo = nview.GetZDO();
            if (zdo == null)
                return;

            zdo.Set(ZdoKey, Sanitize(name));
        }

        // ─────────────────────────────────────────────────────────────
        // READ / WRITE
        // ─────────────────────────────────────────────────────────────

        /// <summary>Returns the vessel's given name, or null when she is still unnamed.</summary>
        public static string Get(Ship ship)
        {
            if (ship == null)
                return null;

            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid())
                return null;

            ZDO zdo = nview.GetZDO();
            if (zdo == null)
                return null;

            string name = zdo.GetString(ZdoKey, "");
            return string.IsNullOrEmpty(name) ? null : name;
        }

        public static void Set(Ship ship, string name)
        {
            Set(ship, name, countChristening: true);
        }

        /// <summary>
        /// <paramref name="countChristening"/> is false when Njord names a hull on the
        /// player's behalf - the free harbour boat arrives already named, and the player did
        /// not christen her. "Boats christened" is a public stat meaning "boats you named",
        /// so counting a gift would inflate it with something nobody did.
        /// </summary>
        public static void Set(Ship ship, string name, bool countChristening)
        {
            if (ship == null)
                return;

            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid())
                return;

            string clean = Sanitize(name);

            // A christening is the first name a hull ever carries. Renaming her later is a
            // rename, not a christening, and counting it would let anyone farm the stat by
            // typing into the same helm repeatedly.
            bool wasUnnamed = string.IsNullOrEmpty(Get(ship));

            if (nview.IsOwner())
            {
                ZDO zdo = nview.GetZDO();
                if (zdo == null)
                    return;

                zdo.Set(ZdoKey, clean);
            }
            else
            {
                // Routed to the ZDO owner, who is the only peer whose write will stick.
                nview.InvokeRPC(RpcName, clean);
            }

            if (countChristening && wasUnnamed && clean.Length > 0)
            {
                Player local = Player.m_localPlayer;
                if (local != null)
                    NjordBarrkbotExport.ReportChristening(local.GetPlayerID(), local.GetPlayerName());
            }

            if (NjordConfig.Debug_Enable.Value)
                NjordDebug.Debug($"[ShipName] {ship.name} christened \"{clean}\" (owner={nview.IsOwner()}).");
        }

        // ─────────────────────────────────────────────────────────────
        // HELPERS
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Strips control characters and rich-text brackets — hover text and the HUD both
        /// render this raw, so an unbalanced tag would garble the whole label.
        /// </summary>
        public static string Sanitize(string name)
        {
            if (string.IsNullOrEmpty(name))
                return "";

            var sb = new StringBuilder(name.Length);

            foreach (char c in name)
            {
                if (c == '<' || c == '>' || char.IsControl(c))
                    continue;

                sb.Append(c);

                if (sb.Length >= MaxLength)
                    break;
            }

            return sb.ToString().Trim();
        }

        /// <summary>Hull type with the "(Clone)" suffix trimmed, e.g. "Karve".</summary>
        public static string GetHullName(Ship ship)
        {
            if (ship == null)
                return "Unknown";

            return ship.gameObject.name.Replace("(Clone)", "").Trim();
        }
    }

    /// <summary>
    /// Bridges Valheim's shared text-entry dialog (the one signs and tamed creatures use)
    /// to a specific ship.
    /// </summary>
    public class NjordShipNameReceiver : TextReceiver
    {
        private readonly Ship _ship;

        public NjordShipNameReceiver(Ship ship)
        {
            _ship = ship;
        }

        public string GetText()
        {
            return NjordShipName.Get(_ship) ?? "";
        }

        public void SetText(string text)
        {
            NjordShipName.Set(_ship, text);
        }
    }
}
