using UnityEngine;
using Njord.Core;

namespace Njord.HUD
{
    public static class NjordHudManager
    {
        private static bool _initialized = false;
        private static bool _hudCreated = false;
        private static bool _stylesCreated = false;

        private static Rect _hudRect;

        // Dragging
        private static bool _dragging = false;
        private static Vector2 _dragStartMouse;
        private static Vector2 _dragStartHud;

        // Styles
        private static GUIStyle _headerStyle;
        private static GUIStyle _headerNameStyle;
        private static GUIStyle _sectionStyle;
        private static GUIStyle _labelStyle;
        private static GUIStyle _smallLabelStyle;
        private static GUIStyle _hpBgStyle;
        private static GUIStyle _hpFillStyle;

        // Background color (slightly darker)
        private static readonly Color _bgColor = new Color(0f, 0f, 0f, 0.70f);

        // Panel size (original v1, grown by one physical centimetre top-to-bottom)
        private const float WIDTH = 360f;
        private const float BASE_HEIGHT = 570f;
        private const float EXTRA_HEIGHT_CM = 1f;

        // Fallback when the platform does not report a display DPI (common on desktop).
        private const float ASSUMED_DPI = 96f;

        private static float PanelHeight => BASE_HEIGHT + CmToPixels(EXTRA_HEIGHT_CM);

        private static float CmToPixels(float cm)
        {
            float dpi = Screen.dpi;
            if (dpi <= 1f || float.IsNaN(dpi) || float.IsInfinity(dpi))
                dpi = ASSUMED_DPI;

            return cm * dpi / 2.54f;
        }

        // ─────────────────────────────────────────────────────────────
        // INITIALIZATION
        // ─────────────────────────────────────────────────────────────

        public static void Initialize()
        {
            if (_initialized)
                return;

            _initialized = true;

            _hudRect = new Rect(
                Plugin.HudPositionX.Value,
                Plugin.HudPositionY.Value,
                WIDTH,
                PanelHeight
            );
        }

        public static void CreateHud()
        {
            if (_hudCreated)
                return;

            _hudCreated = true;

            // Screen.dpi is only trustworthy once the display is up, so take the height
            // again now rather than relying on whatever it read back in Plugin.Awake.
            _hudRect.height = PanelHeight;

            NjordDebug.Info("[HUD] Njord HUD initialized.");
        }

        // ─────────────────────────────────────────────────────────────
        // DRAW
        // ─────────────────────────────────────────────────────────────

        public static void OnGUI()
        {
            if (!_initialized || !_hudCreated)
                return;

            if (!Njord_ShipControlTracker.ShouldShowHud)
                return;

            CreateStylesIfNeeded();

            // Background panel
            GUI.color = _bgColor;
            GUI.Box(_hudRect, GUIContent.none);
            GUI.color = Color.white;

            GUILayout.BeginArea(_hudRect);
            GUILayout.BeginVertical();

            // Header
            GUILayout.Label("⚓ NJORD READOUT ⚓", _headerStyle);
            GUILayout.Space(4f);

            // Vessel
            string givenName = Njord_Telemetry.VesselGivenName;
            string tierStars = Njord_Telemetry.VesselTier;
            string tierSuffix = string.IsNullOrEmpty(tierStars) ? "" : $"  {tierStars}";

            if (!string.IsNullOrEmpty(givenName))
            {
                GUILayout.Label($"Vessel: {givenName}{tierSuffix}", _headerNameStyle);
                GUILayout.Label($"Hull:   {NjordShipyard.DisplayName(Njord_Telemetry.VesselName)}", _smallLabelStyle);
            }
            else
            {
                GUILayout.Label($"Vessel: {NjordShipyard.DisplayName(Njord_Telemetry.VesselName)}{tierSuffix}", _labelStyle);
                GUILayout.Label("Hull:   unnamed  (Alt + Use at the helm to christen)", _smallLabelStyle);
            }

            string status =
                $"Status: {(Njord_Telemetry.IsFloating ? "Floating ✓" : "Not Floating ✗")}   " +
                $"Steering Gate: {(Njord_Telemetry.GateReady ? "Open ✓" : "Closed ✗")}";
            GUILayout.Label(status, _smallLabelStyle);

            GUILayout.Space(4f);

            // ─────────────────────────────────────────────────────────
            // WATERLINE
            // ─────────────────────────────────────────────────────────
            GUILayout.Label("── Waterline ─────────────────────────────", _sectionStyle);

            string wl = Njord_Telemetry.WaterError ? "—" : Njord_Telemetry.WaterLevel.ToString("F2");
            string by = Njord_Telemetry.WaterError ? "—" : Njord_Telemetry.BoatY.ToString("F2");
            string dp = Njord_Telemetry.DepthError ? "—" : Njord_Telemetry.Depth.ToString("F3");

            GUILayout.Label($"Water Level:   {wl}", _labelStyle);
            GUILayout.Label($"Boat Y:        {by}", _labelStyle);
            GUILayout.Label($"Depth:         {dp}   (Disable: {Njord_Telemetry.DisableLevel:F3})", _labelStyle);
            GUILayout.Label($"Readiness:     {Njord_Telemetry.ReadinessTimer:F2} / {Njord_Telemetry.ReadinessMax:F2}", _labelStyle);

            GUILayout.Space(4f);

            // ─────────────────────────────────────────────────────────
            // HULL INTEGRITY
            // ─────────────────────────────────────────────────────────
            GUILayout.Label("── Hull Integrity ───────────────────────", _sectionStyle);

            float hpCurrent = Njord_Telemetry.HPCurrent;
            float hpMax = Mathf.Max(Njord_Telemetry.HPMax, 1f);
            float hpPercent = Mathf.Clamp01(hpCurrent / hpMax);

            GUILayout.Label($"HP: {hpCurrent:F0} / {hpMax:F0}  ({hpPercent * 100f:F1}%)", _labelStyle);

            Rect lastRect = GUILayoutUtility.GetLastRect();
            float barWidth = WIDTH - 20f;
            float barHeight = 10f;
            Rect barRect = new Rect(10f, lastRect.yMax + 2f, barWidth, barHeight);

            GUI.Box(barRect, GUIContent.none, _hpBgStyle);

            Rect fillRect = new Rect(barRect.x, barRect.y, barRect.width * hpPercent, barRect.height);
            GUI.Box(fillRect, GUIContent.none, _hpFillStyle);

            GUILayout.Space(22f);

            // ─────────────────────────────────────────────────────────
            // STEERING
            // ─────────────────────────────────────────────────────────
            GUILayout.Label("── Steering ─────────────────────────────", _sectionStyle);

            string rv = Njord_Telemetry.RudderError ? "—" : Njord_Telemetry.RudderVanilla.ToString("F2");
            string rn = Njord_Telemetry.RudderError ? "—" : Njord_Telemetry.RudderNjord.ToString("F2");

            GUILayout.BeginHorizontal();
            GUILayout.Label($"Vanilla: {rv}", _labelStyle, GUILayout.Width(150f));
            GUILayout.Label($"Njord: {rn}", _labelStyle);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label($"Mult: {Njord_Telemetry.SteeringMultiplier:F2}x", _labelStyle, GUILayout.Width(150f));
            GUILayout.Label($"Gain: {Njord_Telemetry.SteeringGainPerSecond:+0.00;-0.00;0.00}", _labelStyle);
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);

            // ─────────────────────────────────────────────────────────
            // SPEED
            // ─────────────────────────────────────────────────────────
            GUILayout.Label("── Speed ────────────────────────────────", _sectionStyle);

            string nj = Njord_Telemetry.SpeedError ? "—" : Njord_Telemetry.NjordSpeedCurr.ToString("F1");
            string mo = Njord_Telemetry.SpeedError ? "—" : Njord_Telemetry.MortalSpeedCurr.ToString("F1");
            string gi = Njord_Telemetry.SpeedError ? "—" : (Njord_Telemetry.NjordSpeedCurr - Njord_Telemetry.MortalSpeedCurr).ToString("0.0");

            GUILayout.BeginHorizontal();
            GUILayout.Label($"Njord: {nj} m/s", _labelStyle, GUILayout.Width(150f));
            GUILayout.Label($"Mortal: {mo} m/s", _labelStyle);
            GUILayout.EndHorizontal();

            GUILayout.Label($"Gift of the Deep: {gi} m/s", _labelStyle);

            GUILayout.Space(4f);

            // ─────────────────────────────────────────────────────────
            // WIND
            // ─────────────────────────────────────────────────────────
            GUILayout.Label("── Wind ─────────────────────────────────", _sectionStyle);
            GUILayout.Label($"UI Blend:        {Njord_Telemetry.WindUIBlend:F2}", _labelStyle);
            GUILayout.Label(
                $"UI Color:        ({Njord_Telemetry.WindUIColor.r:F2}, {Njord_Telemetry.WindUIColor.g:F2}, {Njord_Telemetry.WindUIColor.b:F2})",
                _labelStyle
            );

            GUILayout.Space(6f);
            GUILayout.Label("Press F7 to toggle HUD (drag anywhere to move)", _smallLabelStyle);

            GUILayout.EndVertical();
            GUILayout.EndArea();

            HandleDragging();
        }

        // ─────────────────────────────────────────────────────────────
        // DRAGGING
        // ─────────────────────────────────────────────────────────────

        private static void HandleDragging()
        {
            Event e = Event.current;
            if (e == null)
                return;

            if (e.type == EventType.MouseDown && e.button == 0 && _hudRect.Contains(e.mousePosition))
            {
                _dragging = true;
                _dragStartMouse = e.mousePosition;
                _dragStartHud = new Vector2(_hudRect.x, _hudRect.y);
                e.Use();
            }

            if (_dragging && e.type == EventType.MouseDrag && e.button == 0)
            {
                Vector2 delta = e.mousePosition - _dragStartMouse;
                _hudRect.x = _dragStartHud.x + delta.x;
                _hudRect.y = _dragStartHud.y + delta.y;
                e.Use();
            }

            if (_dragging && (e.type == EventType.MouseUp || e.rawType == EventType.MouseUp))
            {
                _dragging = false;

                Plugin.HudPositionX.Value = _hudRect.x;
                Plugin.HudPositionY.Value = _hudRect.y;

                e.Use();
            }
        }

        // ─────────────────────────────────────────────────────────────
        // STYLE CREATION
        // ─────────────────────────────────────────────────────────────

        private static void CreateStylesIfNeeded()
        {
            if (_stylesCreated)
                return;

            _stylesCreated = true;

            _headerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.9f, 0.8f, 0.5f) }
            };

            _headerNameStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.9f, 0.8f, 0.5f) }
            };

            _sectionStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.85f, 0.75f, 0.55f) }
            };

            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                normal = { textColor = new Color(0.95f, 0.9f, 0.8f) }
            };

            _smallLabelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                normal = { textColor = new Color(0.95f, 0.9f, 0.8f) }
            };

            // HP bar background
            Texture2D bgTex = new Texture2D(1, 1);
            bgTex.SetPixel(0, 0, new Color(0.2f, 0.05f, 0.05f, 0.8f));
            bgTex.Apply();
            _hpBgStyle = new GUIStyle(GUI.skin.box);
            _hpBgStyle.normal.background = bgTex;

            // HP bar fill
            Texture2D fillTex = new Texture2D(1, 1);
            fillTex.SetPixel(0, 0, new Color(0.1f, 0.7f, 0.1f, 0.9f));
            fillTex.Apply();
            _hpFillStyle = new GUIStyle(GUI.skin.box);
            _hpFillStyle.normal.background = fillTex;
        }
    }
}
