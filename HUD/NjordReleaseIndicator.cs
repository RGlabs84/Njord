using UnityEngine;
using Njord.Core;

namespace Njord.HUD
{
    public static class NjordReleaseIndicator
    {
        private static GUIStyle labelStyle;

        private static void EnsureStyle()
        {
            if (labelStyle != null)
                return;

            labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                normal = { textColor = Color.white }
            };
        }

        public static void Draw()
        {
            if (Player.m_localPlayer == null)
                return;

            if (Njord_ShipControlTracker.CurrentController == 0)
                return;

            if (!Plugin.HudEnabledByUser.Value)
                return;

            EnsureStyle();

            float x = 40f;
            float y = Screen.height - 220f;

            GUI.Label(new Rect(x, y, 400f, 40f), NjordText.L("njord_hud_release"), labelStyle);
        }
    }
}
