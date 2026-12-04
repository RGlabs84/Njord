using System;
using BepInEx.Configuration;
using Njord.Core;
using SharedUI;
using UnityEngine;

namespace Njord.HUD
{
    /// <summary>
    /// Menus schema v2 (2.1.2; libs-Tools/IMPLEMENTATIONS/MENUS-SCHEMA-V2.md, after Let It Grow 0.4.1's Scarecrow panel):
    /// the one window every Njord menu is drawn in.
    ///
    ///   - a real GUI.Window in the shared VikingOS gilt frame, dragged by ANY empty part of it (GUI.DragWindow over the
    ///     whole window runs last, so every control has already taken its own click);
    ///   - it remembers where it was put: two local config entries, written ONCE when the mouse button is let go (a
    ///     ConfigEntry setter rewrites the whole .cfg, so a write per dragged frame is a file write per frame; BarrkUI.md 4);
    ///     -1 means "centred", and a spot saved on a bigger screen is pulled back on;
    ///   - never taller than the screen: the body scrolls instead of running off the bottom;
    ///   - a Close button and a footer that says Esc closes and how to move it; tooltips float at the cursor;
    ///   - it closes itself the moment a vanilla menu (Esc's menu, the inventory) comes up, so clicks can never fall
    ///     through it into a vanilla window.
    /// Input: a Njord window counts as an open shop (StoreGui.IsVisible, Njord_StoreGui_IsVisible_Harbour), which vanilla
    /// asks before freeing the cursor, moving the player, swinging a weapon and zooming the camera on the mouse wheel.
    /// </summary>
    public sealed class NjordWindow
    {
        private readonly int _id;
        private readonly float _width;
        private readonly float _designHeight;
        private readonly Func<ConfigEntry<float>> _x;
        private readonly Func<ConfigEntry<float>> _y;

        private Rect _rect;
        private bool _positionDirty;
        private Vector2 _bodyScroll;
        private Action _header, _body;
        private string _title, _status;

        /// <summary>The status line (the last thing the shop said): wrapped, so a long translation stays inside.</summary>
        private static GUIStyle _statusStyle;
        private static GUIStyle StatusStyle
        {
            get
            {
                if (_statusStyle == null || _statusStyle.font != GiltFrameTheme.Key.font || _statusStyle.fontSize != GiltFrameTheme.Key.fontSize)
                    _statusStyle = new GUIStyle(GiltFrameTheme.Key) { wordWrap = true };
                return _statusStyle;
            }
        }
        private bool _closeClicked;

        private static GUIStyle _tooltipStyle;

        public NjordWindow(string name, float width, float designHeight, Func<ConfigEntry<float>> x, Func<ConfigEntry<float>> y)
        {
            _id = ("Njord_" + name).GetHashCode();
            _width = width;
            _designHeight = designHeight;
            _x = x;
            _y = y;
            _rect = new Rect(0f, 0f, width, designHeight);
        }

        public Rect Rect => _rect;

        /// <summary>Where it was left, or centred; then onto the screen.</summary>
        public void Open()
        {
            _bodyScroll = Vector2.zero;
            _positionDirty = false;
            float x = _x()?.Value ?? -1f;
            float y = _y()?.Value ?? -1f;
            _rect.width = _width;
            _rect.height = Mathf.Min(_designHeight, Mathf.Max(200f, Screen.height));
            _rect.x = x >= 0f ? x : (Screen.width - _rect.width) * 0.5f;
            _rect.y = y >= 0f ? y : (Screen.height - _rect.height) * 0.5f;
            FitToScreen();
        }

        /// <summary>From the owner's Close: keeps a spot that was dragged but never released over the window.</summary>
        public void Closing() => SavePositionIfMoved();

        /// <summary>True when a vanilla menu that takes the cursor is up: the owner closes at once.</summary>
        public static bool VanillaMenuOpen()
        {
            try { return InventoryGui.IsVisible() || Menu.IsVisible() || Minimap.IsOpen(); }
            catch { return false; }
        }

        /// <summary>
        /// Draws the window. <paramref name="header"/> (may be null) stays put at the top; <paramref name="body"/> lays out
        /// the contents (GUILayout, window-local) in a scroll view; <paramref name="status"/> (may be null) sits under it,
        /// above the Close button. Returns true when Close was clicked: the caller closes AFTER this returns, never inside
        /// the layout.
        /// </summary>
        public bool Draw(string title, Action header, Action body, string status)
        {
            GiltFrameTheme.EnsureBuilt(GiltFrameTheme.Gold);

            _title = title;
            _header = header;
            _body = body;
            _status = status;

            // Unity runs a window's callback AFTER the OnGUI that called GUI.Window has returned, not inside GUI.Window. So a
            // Close click set in the callback of pass N is read here, in pass N+1, and consumed. (Resetting the flag before
            // GUI.Window and reading it after, as 2.1.2's first cut did, lost every click: found by Sailwright's port.)
            bool closeClicked = _closeClicked;
            _closeClicked = false;

            FitToScreen();
            Rect before = _rect;
            _rect = GUI.Window(_id, _rect, DrawWindow, GUIContent.none, GUIStyle.none);
            if (_rect.x != before.x || _rect.y != before.y)
            {
                FitToScreen();
                _positionDirty = true;
            }
            if (_positionDirty && !Input.GetMouseButton(0))
                SavePositionIfMoved();

            return closeClicked;
        }

        private void DrawWindow(int id)
        {
            Rect win = new Rect(0f, 0f, _rect.width, _rect.height);
            GiltFrameTheme.DrawWindow(win, _title);

            Rect body = GiltFrameTheme.Body(win);
            GUILayout.BeginArea(body);
            GUILayout.BeginVertical();

            string close = NjordText.L("njord_ui_close");

            // A fixed header (tabs), the body in a scroll view that takes the room that is left, then a fixed status line.
            // At the design height everything fits and no bar shows; on a short screen only the body scrolls.
            try { _header?.Invoke(); }
            catch (Exception e) { NjordDebug.Warn($"[Window] {e.Message}"); }

            _bodyScroll = GUILayout.BeginScrollView(_bodyScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar,
                GUIStyle.none, GUILayout.ExpandHeight(true));
            try { _body?.Invoke(); }
            catch (Exception e) { NjordDebug.Warn($"[Window] {e.Message}"); }
            GUILayout.EndScrollView();

            if (!string.IsNullOrEmpty(_status))
            {
                GUILayout.Space(4f);
                GUILayout.Label(_status, StatusStyle);
            }

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(new GUIContent(close, NjordText.L("njord_ui_close_tip")), GiltFrameTheme.Button, GUILayout.Width(140f)))
                _closeClicked = true;
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
            GUILayout.EndArea();

            // The frame's own footer strip, where every VikingOS window puts its dismissal hint.
            GUI.Label(GiltFrameTheme.FooterLine(win), NjordText.L("njord_ui_footer"), GiltFrameTheme.Footer);

            DrawFloatingTooltip(win);

            // LAST, over the whole window: only a press on empty panel (title, frame, labels, gaps) starts a drag.
            GUI.DragWindow(new Rect(0f, 0f, win.width, win.height));
        }

        private void FitToScreen()
        {
            _rect.height = Mathf.Min(_designHeight, Mathf.Max(200f, Screen.height));
            _rect.x = Mathf.Clamp(_rect.x, 0f, Mathf.Max(0f, Screen.width - _rect.width));
            _rect.y = Mathf.Clamp(_rect.y, 0f, Mathf.Max(0f, Screen.height - _rect.height));
        }

        private void SavePositionIfMoved()
        {
            if (!_positionDirty)
                return;
            _positionDirty = false;

            ConfigEntry<float> x = _x(), y = _y();
            if (x == null || y == null)
                return;

            float nx = Mathf.Round(_rect.x), ny = Mathf.Round(_rect.y);
            if (x.Value != nx) x.Value = nx;
            if (y.Value != ny) y.Value = ny;
        }

        // GUI.tooltip is only filled in the repaint pass AFTER the hovered control drew, so this runs last in the window.
        // Window-local coordinates, clamped inside the window, flipped above the cursor when there is no room below.
        private static void DrawFloatingTooltip(Rect win)
        {
            if (string.IsNullOrEmpty(GUI.tooltip))
                return;

            if (_tooltipStyle == null || _tooltipStyle.normal.background == null)
            {
                var bg = new Texture2D(1, 1);
                bg.SetPixel(0, 0, new Color(0.10f, 0.08f, 0.05f, 0.97f));
                bg.Apply();
                _tooltipStyle = new GUIStyle(GiltFrameTheme.Note)
                {
                    wordWrap = true,
                    padding = new RectOffset(9, 9, 7, 7),
                    normal = { background = bg, textColor = new Color(0.92f, 0.87f, 0.74f, 1f) },
                };
            }

            var content = new GUIContent(GUI.tooltip);
            float width = Mathf.Min(300f, win.width - 24f);
            float height = _tooltipStyle.CalcHeight(content, width);
            Vector2 mouse = Event.current.mousePosition;

            var box = new Rect(mouse.x + 16f, mouse.y + 24f, width, height);
            if (box.xMax > win.width - 8f) box.x = Mathf.Max(8f, win.width - 8f - width);
            if (box.yMax > win.height - 8f) box.y = mouse.y - height - 10f;

            GUI.Label(box, content, _tooltipStyle);
        }
    }
}
