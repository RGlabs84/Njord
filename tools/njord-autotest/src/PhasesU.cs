// Phase U (menus schema v2, 2.1.2): Njord's windows behave like Let It Grow's Scarecrow panel
// (libs-Tools/IMPLEMENTATIONS/MENUS-SCHEMA-V2.md, checklist step 7).
//
// The Harbourmaster's shop on a Haldor stand-in: opens centred at -1; a spot saved far off the screen comes back on;
// while it is open the game counts a shop as open (cursor, input, camera wheel: rule 8 b) and the player takes no input;
// a moved window writes its spot to the config once, when the button is up; a vanilla menu opening closes it; opening
// the Knarr shop closes it (one window at a time); after closing, the player takes input again. Screenshots of both.
using System.Collections;
using Njord.Core;
using Njord.HUD;
using Plugin = Njord.Plugin;
using UnityEngine;

namespace NjordAutoTest
{
    public partial class AutoTest
    {
        IEnumerator PhaseU()
        {
            Player p = Player.m_localPlayer;
            GameObject keeper = Spawn("Haldor", p.transform.position + p.transform.forward * 4f + Vector3.up * 0.2f, Quaternion.LookRotation(-p.transform.forward));
            Trader trader = keeper != null ? keeper.GetComponent<Trader>() : null;
            Check(trader != null, "U: a trader to open the shop on", trader != null ? V(trader.transform.position) : "Haldor prefab missing");
            if (trader == null) yield break;

            float wasX = Plugin.ShipwrightWindowX.Value, wasY = Plugin.ShipwrightWindowY.Value;
            bool inputBefore = p.TakeInput();

            // Centred at -1.
            Plugin.ShipwrightWindowX.Value = -1f;
            Plugin.ShipwrightWindowY.Value = -1f;
            NjordShipwrightPanel.Open(trader);
            yield return Sec(0.5f);
            Rect r = NjordShipwrightPanel.Window.Rect;
            float cx = r.x + r.width / 2f, cy = r.y + r.height / 2f;
            Check(Mathf.Abs(cx - Screen.width / 2f) <= 2f && Mathf.Abs(cy - Screen.height / 2f) <= 2f, "U: opens centred when no spot is saved",
                $"{R(r)} on a {Screen.width}x{Screen.height} screen");
            Check(OnScreen(r), "U: the window is on the screen and no taller than it", R(r));
            yield return Shot("U-shipwright-window", null, keepHud: true);

            // The game treats it as an open shop; the player takes no input.
            Check(StoreGui.IsVisible() && !p.TakeInput(), "U: while open the game counts a shop as open and the player takes no input",
                $"StoreGui.IsVisible {StoreGui.IsVisible()}, Player.TakeInput {p.TakeInput()} (before opening: {inputBefore}), cursor {Cursor.lockState} visible {Cursor.visible}");

            // A moved window saves its spot once, when the button is up.
            NjordShipwrightPanel.Window._rect.x = 123f;
            NjordShipwrightPanel.Window._rect.y = 45f;
            NjordShipwrightPanel.Window._positionDirty = true;
            yield return Sec(0.3f);
            Check(Plugin.ShipwrightWindowX.Value == 123f && Plugin.ShipwrightWindowY.Value == 45f, "U: a moved window remembers its spot",
                $"config X {Plugin.ShipwrightWindowX.Value}, Y {Plugin.ShipwrightWindowY.Value} (want 123, 45)");
            NjordShipwrightPanel.Close();
            yield return null;

            // Reopens there; a spot far off the screen comes back on.
            NjordShipwrightPanel.Open(trader);
            yield return Sec(0.3f);
            Rect back = NjordShipwrightPanel.Window.Rect;
            Check(back.x == 123f && back.y == 45f, "U: it opens where it was left", R(back));
            NjordShipwrightPanel.Close();
            Plugin.ShipwrightWindowX.Value = 99999f;
            Plugin.ShipwrightWindowY.Value = 99999f;
            NjordShipwrightPanel.Open(trader);
            yield return Sec(0.3f);
            Rect clamped = NjordShipwrightPanel.Window.Rect;
            Check(OnScreen(clamped), "U: a spot saved off the screen is pulled back on", $"saved 99999, 99999 -> {R(clamped)}");

            // A vanilla menu opening closes it.
            InventoryGui.instance.Show(null);
            yield return Sec(0.5f);
            bool closedByInventory = !NjordShipwrightPanel.IsOpen;
            InventoryGui.instance.Hide();
            yield return Sec(0.5f);
            Check(closedByInventory, "U: the inventory opening closes it", closedByInventory ? "closed" : "still open with the inventory up");

            // The Close button: its click is set in the window callback (which Unity runs after OnGUI returns) and must
            // reach the panel in the next pass (MENUS-SCHEMA-V2 rule 10b).
            NjordShipwrightPanel.Open(trader);
            yield return Sec(0.3f);
            NjordShipwrightPanel.Window._closeClicked = true;   // what the button's click sets
            yield return Sec(0.3f);
            Check(!NjordShipwrightPanel.IsOpen, "U: a Close click closes the window", NjordShipwrightPanel.IsOpen ? "still open after the click" : "closed");
            if (NjordShipwrightPanel.IsOpen) NjordShipwrightPanel.Close();

            // One Njord window at a time: the Knarr shop (on any hull) closes the Harbourmaster's.
            GameObject hull = Spawn("Karve", p.transform.position + p.transform.right * 6f + Vector3.up * 1f, Quaternion.identity);
            Ship ship = hull != null ? hull.GetComponent<Ship>() : null;
            NjordShipwrightPanel.Open(trader);
            yield return Sec(0.3f);
            if (ship != null)
            {
                NjordKnarrShopPanel.Open(ship, false);
                yield return Sec(0.5f);
                Check(NjordKnarrShopPanel.IsOpen && !NjordShipwrightPanel.IsOpen, "U: opening the Knarr shop closes the Harbourmaster's (one window at a time)",
                    $"Knarr shop {NjordKnarrShopPanel.IsOpen}, Harbourmaster's {NjordShipwrightPanel.IsOpen}");
                Check(OnScreen(NjordKnarrShopPanel.Window.Rect), "U: the Knarr shop window is on the screen", R(NjordKnarrShopPanel.Window.Rect));
                yield return Shot("U-knarr-shop-window", null, keepHud: true);
                NjordKnarrShopPanel.Close();
            }
            else
            {
                Result("SKIP", "U: one window at a time", "no Karve prefab to open a shop on");
                NjordShipwrightPanel.Close();
            }
            yield return Sec(0.3f);

            Check(!StoreGui.IsVisible() && p.TakeInput() == inputBefore, "U: after closing, the player takes input again",
                $"StoreGui.IsVisible {StoreGui.IsVisible()}, Player.TakeInput {p.TakeInput()} (before: {inputBefore})");

            Plugin.ShipwrightWindowX.Value = wasX;
            Plugin.ShipwrightWindowY.Value = wasY;
            foreach (GameObject go in new[] { keeper, hull })
            {
                if (go == null) continue;
                ZNetView nv = go.GetComponent<ZNetView>();
                if (nv != null && nv.IsValid()) ZNetScene.instance.Destroy(go);
                else Object.Destroy(go);
            }
        }

        static bool OnScreen(Rect r) =>
            r.x >= 0f && r.y >= 0f && r.xMax <= Screen.width + 0.5f && r.yMax <= Screen.height + 0.5f && r.height <= Screen.height;

        static string R(Rect r) => $"({r.x:0},{r.y:0} {r.width:0}x{r.height:0})";
    }
}
