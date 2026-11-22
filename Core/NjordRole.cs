using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Njord.Core
{
    public enum NjordNetRole
    {
        Unknown,
        DedicatedServer,
        PlayerHost,
        Client
    }

    /// <summary>
    /// Which machine this is, and what it is therefore able to do.
    ///
    /// THE DISTINCTION THAT MATTERS, and the one Njord got wrong for the whole of v2's first
    /// week: IsServer() tells you who has AUTHORITY. It does not tell you who has a BODY.
    ///
    ///   DedicatedServer - headless authority. It holds the full ZDO table and decides
    ///                     everything, but it has no local player, and outside the world
    ///                     origin it has no instantiated objects, no colliders and no
    ///                     heightmaps. Locations only ghost-generate there. It can decide.
    ///                     It cannot measure.
    ///   PlayerHost      - a listen server, and also plain singleplayer. Authority AND a body
    ///                     in one process, so it may do both.
    ///   Client          - a guest. Partial world, no authority, but real physics wherever
    ///                     its player is standing.
    ///
    /// Njord's Harbourmaster is sited by raycast: shoreline ring-sampling, a beach band
    /// measured against the waterline, a depth probe out to sea, and a SnapToGround that has
    /// to land on a settled heightmap. Every one of those needs a body. Asking the dedicated
    /// server to do it meant asking the one machine in the session that physically cannot -
    /// which is why the placement loop waited forever, and why it kept waiting even with a
    /// player standing on the spot. The player had loaded that ground. The server had not.
    /// </summary>
    public static class NjordRole
    {
        private static bool? _headless;
        private static NjordNetRole _role = NjordNetRole.Unknown;

        public static bool IsHeadless
        {
            get
            {
                if (!_headless.HasValue)
                {
                    try { _headless = SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null; }
                    catch { _headless = false; }
                }
                return _headless.Value;
            }
        }

        public static NjordNetRole Role
        {
            get
            {
                if (_role == NjordNetRole.Unknown && ZNet.instance != null)
                {
                    _role = ZNet.instance.IsServer()
                        ? (IsHeadless ? NjordNetRole.DedicatedServer : NjordNetRole.PlayerHost)
                        : NjordNetRole.Client;
                }
                return _role;
            }
        }

        /// <summary>Has authority: owns the ledger, decides who may place her.</summary>
        public static bool IsAuthority =>
            Role == NjordNetRole.DedicatedServer || Role == NjordNetRole.PlayerHost;

        /// <summary>Has a player, colliders and heightmaps, so it can measure ground.</summary>
        public static bool CanMeasureGround =>
            Role == NjordNetRole.PlayerHost || Role == NjordNetRole.Client;

        /// <summary>A fresh ZRoutedRpc means a fresh world session; re-detect next time asked.</summary>
        public static void Forget() => _role = NjordNetRole.Unknown;

        /// <summary>
        /// Whether the person at this keyboard is an admin on this server.
        ///
        /// WHY NOT JUST ZNet.LocalPlayerIsAdminOrHost(). Because it is wrong whenever
        /// adminlist.txt holds bare Steam IDs, which is how almost everyone writes it:
        ///
        ///     PlayerIsAdmin does  adminList.Contains(networkUserId.ToString())
        ///
        /// and that ToString() is the QUALIFIED form, "Steam_7656…". A list line of plain
        /// "7656…" never matches it, so a genuine admin is told they are not one. Vanilla's own
        /// ListContainsId - which is what the SERVER uses in RPC_RemoteCommand - does the
        /// fallback to the bare id, which is exactly why devcommands work from the same seat
        /// where Njord refused: the server recognised the admin and the client did not.
        ///
        /// So this normalises both sides the way ListContainsId does, and when it genuinely
        /// cannot tell it answers YES: the server re-checks every write regardless, so failing
        /// open here costs nothing and failing closed locks a real admin out of their own mod.
        /// </summary>
        /// <summary>
        /// What THIS machine can say about whether the person here is an admin.
        ///
        /// It is never the last word. adminlist.txt lives on the server; a client only has
        /// whatever copy was pushed to it, matched against whatever form its platform reports
        /// its own id in - and on a crossplay session those two can disagree in ways that are
        /// invisible from either end. Njord refused a genuine admin on 1.9.5 for a reason I
        /// could not pin down from the logs, so this no longer decides anything on its own:
        /// only a POSITIVE, well-founded "not an admin" is treated as a refusal, and the
        /// commands proceed on Unknown because the server re-checks every write anyway.
        ///
        /// njord.whoami prints everything this reads, so the next disagreement is answered by
        /// looking rather than by theorising.
        /// </summary>
        public static AdminVerdict LocalAdminVerdict()
        {
            try
            {
                if (ZNet.instance == null)
                    return AdminVerdict.Unknown;

                if (ZNet.instance.IsServer())
                    return AdminVerdict.Admin;

                if (ZNet.instance.LocalPlayerIsAdminOrHost())
                    return AdminVerdict.Admin;

                string id = LocalUserId();
                if (string.IsNullOrEmpty(id))
                    return AdminVerdict.Unknown;

                List<string> admins = ZNet.instance.GetAdminList();
                if (admins == null || admins.Count == 0)
                    return AdminVerdict.Unknown;   // no list to judge against is not a verdict

                return AdminListContains(id) ? AdminVerdict.Admin : AdminVerdict.NotAdmin;
            }
            catch
            {
                return AdminVerdict.Unknown;
            }
        }

        public static bool LocalIsAdmin() => LocalAdminVerdict() != AdminVerdict.NotAdmin;

        /// <summary>Everything the local admin check reads, for njord.whoami.</summary>
        public static string DescribeLocalAdmin()
        {
            var sb = new System.Text.StringBuilder();

            sb.AppendLine($"  role:            {Role} (headless={IsHeadless})");
            sb.AppendLine($"  local user id:   {LocalUserId() ?? "<could not resolve>"}");
            sb.AppendLine($"  normalised:      {Bare(LocalUserId()) ?? "<none>"}");

            try
            {
                sb.AppendLine($"  vanilla says:    LocalPlayerIsAdminOrHost={ZNet.instance?.LocalPlayerIsAdminOrHost()}");
            }
            catch (System.Exception e)
            {
                sb.AppendLine($"  vanilla says:    threw ({e.Message})");
            }

            List<string> admins = null;
            try { admins = ZNet.instance?.GetAdminList(); } catch { }

            if (admins == null)
                sb.AppendLine("  admin list:      <null - not synced to this machine>");
            else if (admins.Count == 0)
                sb.AppendLine("  admin list:      <empty - not synced to this machine>");
            else
            {
                sb.AppendLine($"  admin list:      {admins.Count} entr(y/ies) as this machine sees them:");
                foreach (string a in admins)
                    sb.AppendLine($"      \"{a}\"  -> normalised \"{Bare(a)}\"");
            }

            sb.Append($"  verdict:         {LocalAdminVerdict()}");
            return sb.ToString();
        }

        private static string LocalUserId()
        {
            try
            {
                var type = AccessTools.TypeByName("UserInfo");
                if (type == null) return null;

                object user = AccessTools.Method(type, "GetLocalUser")?.Invoke(null, null);
                if (user == null) return null;

                // Plain reflection rather than AccessTools here. UserId is a FIELD on this
                // build, and AccessTools.Property logs a HarmonyX warning when it misses -
                // so the property-then-field probe worked but printed
                // "Could not find property for type UserInfo and name UserId" every time,
                // four times per whoami. A lookup that is expected to miss should not shout.
                const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic
                                       | BindingFlags.Instance | BindingFlags.Static;

                object id = type.GetField("UserId", Any)?.GetValue(user)
                            ?? type.GetProperty("UserId", Any)?.GetValue(user);

                return id?.ToString();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Match an id against adminlist.txt the way vanilla's ListContainsId does: qualified
        /// ("Steam_7656…"), bare ("7656…") and platform-slashed ("playfab/427F…") forms all
        /// name the same person, and real admin lists contain a mixture of all three.
        /// </summary>
        private static bool AdminListContains(string id)
        {
            List<string> admins = ZNet.instance?.GetAdminList();
            if (admins == null || string.IsNullOrEmpty(id))
                return false;

            if (admins.Contains(id))
                return true;

            string wanted = Bare(id);

            foreach (string entry in admins)
            {
                if (string.IsNullOrEmpty(entry) || entry.StartsWith("//"))
                    continue;

                if (Bare(entry) == wanted)
                    return true;
            }

            return false;
        }

        private static string Bare(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;

            int slash = s.LastIndexOf('/');          // playfab/427F…
            if (slash >= 0 && slash + 1 < s.Length) s = s.Substring(slash + 1);

            int under = s.LastIndexOf('_');          // Steam_7656…
            if (under >= 0 && under + 1 < s.Length) s = s.Substring(under + 1);

            return s.Trim();
        }

        /// <summary>
        /// What the authority can say about whether a routed-RPC sender is an admin.
        ///
        /// Three answers, not two, and the third is the important one. Resolving a sender means
        /// finding their peer and reading its socket host name, and that can fail for reasons
        /// that say nothing about the person: a peer mid-handshake, a uid that does not map the
        /// way it is assumed to. Collapsing "I could not tell" into "not an admin" would make
        /// the server undo a placement a real admin just made - she would appear and then
        /// vanish a moment later, which is a far worse thing to debug than a stray NPC on a
        /// private server. Refuse only what is positively known to be unauthorised.
        /// </summary>
        public enum AdminVerdict { Admin, NotAdmin, Unknown }

        public static AdminVerdict SenderAdminVerdict(long sender)
        {
            try
            {
                if (ZNet.instance == null)
                    return AdminVerdict.Unknown;

                if (sender == ZDOMan.GetSessionID())
                    return AdminVerdict.Admin;

                ZNetPeer peer = ZNet.instance.GetPeer(sender);
                string host = peer?.m_socket?.GetHostName();

                if (string.IsNullOrEmpty(host))
                    return AdminVerdict.Unknown;

                List<string> admins = ZNet.instance.GetAdminList();
                if (admins == null)
                    return AdminVerdict.Unknown;

                return AdminListContains(host) ? AdminVerdict.Admin : AdminVerdict.NotAdmin;
            }
            catch
            {
                return AdminVerdict.Unknown;
            }
        }

        public static bool SenderIsAdmin(long sender) =>
            SenderAdminVerdict(sender) == AdminVerdict.Admin;
    }
}
