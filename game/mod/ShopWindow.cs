using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HeavyMetalMachines;
using HeavyMetalMachines.Bank;
using HeavyMetalMachines.Combat;
using HeavyMetalMachines.Combat.Gadget;
using HeavyMetalMachines.Frontend;
using HeavyMetalMachines.Match;
using Hoplon.Unity.Loading;
using Pocketverse;
using SharedUtils.Loading;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// The 2017 garage shop window, drawn again. Its pictures and the place of every piece come from the September 2017
    /// game (level3, "Gadget_group": HudGarageShopController), exported to assets/shop2017 (layout.json in 1920x1080
    /// screen pixels). Static pieces are drawn as they were; the rows (skill 1, skill 2, ultimate, machine), the upgrade
    /// slots and their states (bought, blocked, no scrap, hover, sell, buyback), the balance and the tooltip are filled
    /// from the local car. Opens while the car is in its team's garage, like 2017. Clicks send /upbuy NAME or /upsell NAME
    /// to the server (UpgradeShop), which checks and applies them.
    /// The current game has no upgrade icons any more, so a slot shows its gadget's icon and the upgrade's number.
    /// </summary>
    public class ShopWindow : MonoBehaviour, IDynamicAssetListener<Texture2D>
    {
        [Serializable] private class Piece { public bool shown; public string name, sprite, text; public float x, y, w, h; public int depth; public bool sliced; public int[] border; public float[] color; }

        public const KeyCode OpenKey = KeyCode.B;
        private static bool? _enabled; // the API's "upgrades" (null = not answered yet)
        private static Piece[] _static;
        private static readonly Dictionary<string, Texture2D> Images = new Dictionary<string, Texture2D>();
        private static readonly Dictionary<string, Texture2D> GameIcons = new Dictionary<string, Texture2D>();
        private static readonly HashSet<string> IconAsked = new HashSet<string>();

        private bool _open, _closedByUser, _wasInGarage, _loggedInside;
        private readonly HashSet<string> _boughtThisVisit = new HashSet<string>();
        private UpgradeShop.Offer _hover, _shown;
        private float _nextClick;
        private GUIStyle _label, _small, _title, _desc, _price, _num;

        // the 2017 rows: background top (y), first slot (x, y), slot step
        private static readonly float[] RowY = { 220f, 407f, 596f, 843f };
        private static readonly float[] SlotX = { 550f, 548f, 635f, 547f };
        private static readonly float[] SlotY = { 253f, 440f, 625f, 878f };
        private static readonly float[] Step = { 148f, 148f, 148f, 111f };
        private static readonly string[] RowNames = { "3_skill_1_group", "4_skill_2_group", "5_skill_ultimate_group", "6_generic_group" };

        public static void Attach(HMMHub hub)
        {
            if (Entry.ServerMode || Entry.Headless) return;
            if (hub.GetComponent<ShopWindow>() == null) hub.gameObject.AddComponent<ShopWindow>();
        }

        private void Start()
        {
            if (_enabled == null) StartCoroutine(AskApi());
        }

        private IEnumerator AskApi()
        {
            UnityEngine.Networking.UnityWebRequest req = null;
            try { req = ArenaHubStore.Begin("GET", "/launcher"); }
            catch { _enabled = false; yield break; }
            using (req)
            {
                yield return req.SendWebRequest();
                string text = null;
                try { text = ArenaHubStore.Finish(req); } catch { }
                _enabled = text != null && text.Replace(" ", "").IndexOf("\"upgrades\":true", StringComparison.OrdinalIgnoreCase) >= 0;
                Log.Info("upgrade shop " + (_enabled == true ? "on (server)" : "off"));
            }
        }

        // ---------------------------------------------------------------- state

        private static PlayerData Me => GameHubBehaviour.Hub?.Players?.CurrentPlayerData;

        private static CombatObject MyCombat()
        {
            PlayerData p = Me;
            return p?.CharacterInstance == null ? null : p.CharacterInstance.GetBitComponent<CombatObject>();
        }

        private static int MyScrap()
        {
            PlayerData p = Me;
            PlayerStats s = p?.CharacterInstance == null ? null : p.CharacterInstance.GetBitComponent<PlayerStats>();
            return s == null ? 0 : s.Scrap;
        }

        private bool _inside;
        private bool _toggled;      // opened with B away from the garage
        private float _nextDiag;

        private void Update()
        {
            if (_enabled != true) { _open = false; return; }
            HMMHub hub = GameHubBehaviour.Hub;
            bool key = !UICamera.inputHasFocus && Input.GetKeyDown(OpenKey);
            CombatObject me = MyCombat();
            bool game = hub != null && hub.State.Current != null && hub.State.Current.StateKind == GameState.GameStateKind.Game;
            if (!game || me == null)
            {
                if (key) Log.Info($"shop window: B ignored (game={game} car={(me != null)} state={hub?.State.Current?.StateKind})");
                _open = false;
                return;
            }
            bool inside = UpgradeShop.InGarage(me);
            if (inside && !_wasInGarage) { _closedByUser = false; _toggled = false; _boughtThisVisit.Clear(); }
            if (!inside && _wasInGarage) { _boughtThisVisit.Clear(); _toggled = false; }
            _wasInGarage = inside;
            _inside = inside;

            // 2017 had its own key (ControlAction.GUIOpenShop); here B opens/closes it anywhere in the match (buying only
            // works in the garage), Esc closes it. Not while typing in chat.
            if (key)
            {
                if (inside) _closedByUser = !_closedByUser;
                else _toggled = !_toggled;
                if (Time.unscaledTime >= _nextDiag) { _nextDiag = Time.unscaledTime + 5f; Diag(me); }
            }
            else if (!UICamera.inputHasFocus && Input.GetKeyDown(KeyCode.Escape)) { _closedByUser = inside || _closedByUser; _toggled = false; }

            bool open = inside ? !_closedByUser : _toggled;
            if (inside != _loggedInside || open != _open)
                Log.Info($"shop window: garage={inside} open={open} scrap={MyScrap()} offers={UpgradeShop.List(me).Count}");
            _loggedInside = inside;
            _open = open;
        }

        private static void Diag(CombatObject me)
        {
            try
            {
                var gs = UnityEngine.Object.FindObjectsOfType<GarageController>();
                var parts = gs.Select(g =>
                {
                    Collider c = g.GetComponent<Collider>() ?? g.GetComponentInChildren<Collider>();
                    return $"{g.Team}@{g.transform.position} dist={UpgradeShop.FlatDistance(g.transform.position, me.transform.position):0} col={(c == null ? "none" : c.bounds.ToString())}";
                }).ToArray();
                Log.Info($"shop window: car team={me.Team} pos={me.transform.position} garages={gs.Length} [{string.Join("; ", parts)}]");
            }
            catch (Exception e) { Log.Info("shop window diag: " + e.Message); }
        }

        // ---------------------------------------------------------------- pictures

        private static Texture2D Img(string sprite)
        {
            Texture2D t;
            if (Images.TryGetValue(sprite, out t)) return t;
            t = null;
            try
            {
                using (Stream s = typeof(ShopWindow).Assembly.GetManifestResourceStream("HmmReborn.shop2017." + sprite + ".png"))
                {
                    if (s != null)
                    {
                        var data = new byte[s.Length];
                        int read = 0;
                        while (read < data.Length) { int r = s.Read(data, read, data.Length - read); if (r <= 0) break; read += r; }
                        t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        ImageConversion.LoadImage(t, data);
                        t.wrapMode = TextureWrapMode.Clamp;
                    }
                }
            }
            catch (Exception e) { Log.Error("shop image " + sprite + ": " + e.Message); }
            Images[sprite] = t;
            return t;
        }

        private static Piece[] Static()
        {
            if (_static != null) return _static;
            try
            {
                using (Stream s = typeof(ShopWindow).Assembly.GetManifestResourceStream("HmmReborn.shop2017.layout.json"))
                using (var r = new StreamReader(s))
                {
                    // JsonUtility leaves arrays of mod types empty: each piece (flat, no nested object) is read alone
                    var all = System.Text.RegularExpressions.Regex.Matches(r.ReadToEnd(), @"\{[^{}]*\}")
                        .Cast<System.Text.RegularExpressions.Match>().Select(m => JsonUtility.FromJson<Piece>(m.Value))
                        .Where(p => p != null && p.name != null).ToArray();
                    Log.Info("shop layout: " + all.Length + " pieces");
                    // the dynamic parts are drawn from the car; texts too (the 2017 ones were placeholders)
                    _static = all.Where(p => p.shown && !string.IsNullOrEmpty(p.sprite)
                                             && p.name.IndexOf("upgrades_grid", StringComparison.Ordinal) < 0
                                             && p.name.IndexOf("3_slot_ult", StringComparison.Ordinal) < 0
                                             && p.name.IndexOf("2_gadget_icon", StringComparison.Ordinal) < 0
                                             && p.name.IndexOf("10_tooltip/5_balance_group/2_balancegroup", StringComparison.Ordinal) < 0)
                                 .OrderBy(p => p.depth).ToArray();
                }
            }
            catch (Exception e) { Log.Error("shop layout: " + e.Message); _static = new Piece[0]; }
            return _static;
        }

        private static Piece Find(string name) =>
            Static().FirstOrDefault(p => p.name.EndsWith(name, StringComparison.Ordinal));

        // the gadget's icon from the current game (loaded by name, like the HUD)
        private Texture2D GadgetIcon(GadgetSlot slot)
        {
            PlayerData p = Me;
            if (p == null) return null;
            string name;
            try { name = HudUtils.GetGadgetIconName(p, slot); } catch { return null; }
            if (string.IsNullOrEmpty(name)) return null;
            Texture2D t;
            if (GameIcons.TryGetValue(name, out t)) return t;
            if (IconAsked.Add(name))
            {
                try { if (!Loading.TextureManager.GetAssetAsync(name, this)) Log.Info("shop: no icon " + name); }
                catch (Exception e) { Log.Info("shop icon " + name + ": " + e.Message); }
            }
            return null;
        }

        public void OnAssetLoaded(string name, Texture2D texture)
        {
            if (texture != null) GameIcons[name] = texture;
        }

        // ---------------------------------------------------------------- drawing

        private static void Draw(string sprite, float x, float y, float w, float h, Color? tint = null, int[] border = null)
        {
            Texture2D t = Img(sprite);
            if (t == null) return;
            Color c = tint ?? Color.white;
            if (border != null && border.Any(b => b > 0) && Event.current.type == EventType.Repaint)
                Graphics.DrawTexture(new Rect(x, y, w, h), t, new Rect(0, 0, 1, 1), border[0], border[2], border[3], border[1], c * 0.5f);
            else
            {
                Color old = GUI.color; GUI.color = c;
                GUI.DrawTexture(new Rect(x, y, w, h), t);
                GUI.color = old;
            }
        }

        private void Styles(float s)
        {
            if (_label != null) return;
            _label = new GUIStyle(GUI.skin.label) { fontSize = 18, alignment = TextAnchor.MiddleLeft, fontStyle = FontStyle.Bold };
            _label.normal.textColor = new Color(0.85f, 0.95f, 1f);
            _small = new GUIStyle(_label) { fontSize = 15, fontStyle = FontStyle.Normal };
            _title = new GUIStyle(_label) { fontSize = 26, wordWrap = true };
            _desc = new GUIStyle(_small) { fontSize = 17, wordWrap = true, alignment = TextAnchor.UpperLeft };
            _price = new GUIStyle(_label) { fontSize = 20, alignment = TextAnchor.MiddleCenter };
            _num = new GUIStyle(_label) { fontSize = 22, alignment = TextAnchor.LowerRight };
            _num.normal.textColor = Color.white;
        }

        private static void Text(string text, float x, float y, float w, float h, GUIStyle st, Color? color = null)
        {
            if (color.HasValue) { var c = new GUIStyle(st); c.normal.textColor = color.Value; st = c; }
            GUI.Label(new Rect(x, y, w, h), text, st);
        }

        private void OnGUI()
        {
            if (!_open) return;
            CombatObject me = MyCombat();
            if (me == null) return;
            float s = Screen.height / 1080f;
            GUI.depth = -500;
            Matrix4x4 old = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - 1920f * s) / 2f, 0f, 0f), Quaternion.identity, new Vector3(s, s, 1f));
            Styles(s);
            try { DrawWindow(me); }
            catch (Exception e) { Log.Error("shop window: " + e); _open = false; }
            GUI.matrix = old;
        }

        private void DrawWindow(CombatObject me)
        {
            // the 2017 window, as it was
            foreach (Piece p in Static())
                Draw(p.sprite, p.x, p.y, p.w, p.h, (p.color != null && p.color.Length >= 4 ? new Color(p.color[0], p.color[1], p.color[2], p.color[3]) : Color.white), p.sliced ? p.border : null);

            int scrap = MyScrap();
            Text(scrap.ToString(), 492, 62, 160, 46, _title);                                  // 3_balance_label
            Text("<color=#49afc1>Oficina</color>", 838, 70, 214, 24, _label);                  // 4_title_label
            Text("B / ESC\nfecha", 1080, 62, 80, 50, _small);
            Text("MELHORIAS DAS ARMAS", 671, 211, 300, 22, _label);
            Text("MELHORIAS DAS MÁQUINAS", 676, 835, 320, 22, _label);

            if (!_inside) Text("<color=#ffcc00>Vá para a oficina do seu time para comprar ou vender.</color>", 671, 160, 700, 30, _label);
            List<UpgradeShop.Offer> list = UpgradeShop.List(me);
            _hover = null;
            Vector2 mouse = Event.current.mousePosition;
            for (int row = 0; row < 4; row++) DrawRow(me, list, row, scrap, mouse);
            if (_hover != null) _shown = _hover;
            if (_shown != null && !list.Any(o => o.Name == _shown.Name)) _shown = null;
            DrawTooltip(list, _shown ?? list.FirstOrDefault(), scrap);
        }

        private void DrawRow(CombatObject me, List<UpgradeShop.Offer> list, int row, int scrap, Vector2 mouse)
        {
            var offers = list.Where(o => o.Row == row).ToList();
            GadgetSlot slot = row < 3 ? UpgradeShop.RowCapSlot[row] : (offers.Count > 0 ? offers[0].Slot : GadgetSlot.GenericGadget);
            int max = UpgradeShop.RowMax(row), bought = UpgradeShop.RowBought(list, row);

            // gadget icon on its round base, and "bought/max"
            Texture2D icon = GadgetIcon(slot);
            float iy = RowY[row] + 26f;
            bool rowHover = _hover != null && _hover.Row == row || offers.Any(o => o == _shown);
            Draw("base_main_skill", 397, iy, 112, 112);
            if (icon != null) GUI.DrawTexture(new Rect(405, iy + 8, 97, 97), icon, ScaleMode.ScaleToFit);
            Draw("base_skill", 409, iy + 77, 88, 28);
            if (rowHover) Draw("main_hover_upgrades", 391, iy - 22, 124, 156);
            Text(max > 0 ? $"{bought}/{max}" : bought.ToString(), 409, iy + 79, 88, 24, _price);
            if (offers.Count == 0) { Text("Sem melhorias nesta habilidade", 560, RowY[row] + 70, 400, 30, _small, new Color(1, 1, 1, 0.5f)); return; }

            bool limit = max > 0 && bought >= max;
            bool wide = row == 2 && offers.Count == 1;
            for (int i = 0; i < offers.Count && i < 5; i++)
            {
                UpgradeShop.Offer o = offers[i];
                float w = wide ? 350f : 88f, h = 88f;
                float x = SlotX[row] + i * Step[row], y = SlotY[row];
                var r = new Rect(x, y, w, h);
                bool isBought = o.Upgrade.Level > 0, full = o.Upgrade.Level >= o.Upgrade.MaxLevel;
                int price = UpgradeShop.BuyPrice(o.Upgrade);
                bool hover = r.Contains(mouse);
                if (hover) _hover = o;

                if (hover) Draw("main_hover_upgrades", x - 19, y - 21, w + 40, h + 67);
                Draw("slot_base", x, y, w, h);
                if (icon != null) GUI.DrawTexture(new Rect(x + 8, y + 8, wide ? h - 16 : w - 16, h - 16), icon, ScaleMode.ScaleToFit);
                Text((o.Index + 1).ToString(), x, y, w - 6, h - 4, _num);
                Draw("slot_buy_border", x, y, w, h);
                if (isBought) Draw("slot_purchased_border", x - 1, y, w + 2, h);
                else if (limit) Draw("slot_block", x, y - 5, w, h + 10);
                else if (scrap < price) Draw("slot_no_balance", x - 6, y - 5, w + 14, h + 14);

                // price under the slot
                if (!full)
                {
                    Draw("base_balance", x, y + 83, wide ? w : 88, 38);
                    Draw("balance_shop", x + 16, y + 95, 18, 18);
                    Text(price.ToString(), x + 7, y + 89, (wide ? w : 88) - 7, 28, _price, scrap >= price && !limit ? (Color?)null : new Color(1f, 0.45f, 0.4f));
                }
                if (hover && isBought)
                {
                    bool buyback = _boughtThisVisit.Contains(o.Name);
                    Draw(buyback ? "buyback_icon" : "sell_icon", buyback ? x + 6 : x - 62, buyback ? y + 8 : y + 11, buyback ? 151 : 137, buyback ? 148 : 135);
                }

                if (_inside && hover && Event.current.type == EventType.MouseDown && Event.current.button == 0 && Time.unscaledTime >= _nextClick)
                {
                    _nextClick = Time.unscaledTime + 0.25f;
                    Event.current.Use();
                    if (!full && !(limit && !isBought)) Send("/upbuy " + o.Name, o.Name, true);
                    else if (isBought) Send("/upsell " + o.Name, o.Name, false);
                }
            }
        }

        private void Send(string cmd, string name, bool buy)
        {
            try
            {
                GameHubBehaviour.Hub.Chat.DispatchReliable(new byte[0]).ReceiveMessage(false, cmd);
                if (buy) _boughtThisVisit.Add(name); else _boughtThisVisit.Remove(name);
            }
            catch (Exception e) { Log.Error("shop send: " + e.Message); }
        }

        private void DrawTooltip(List<UpgradeShop.Offer> list, UpgradeShop.Offer o, int scrap)
        {
            if (o == null) return;
            string gadget = string.IsNullOrEmpty(o.Gadget.Info.Name) ? o.Slot.ToString() : o.Gadget.Info.Name;
            Texture2D icon = GadgetIcon(o.Slot);
            if (icon != null) GUI.DrawTexture(new Rect(1241, 286, 71, 71), icon, ScaleMode.ScaleToFit);
            Text($"{gadget} {o.Index + 1}", 1335, 278, 300, 44, _title);
            Text(o.Upgrade.MaxLevel > 1 ? $"Nível {o.Upgrade.Level}/{o.Upgrade.MaxLevel}" : (o.Upgrade.Level > 0 ? "Comprada" : "Não comprada"), 1336, 322, 300, 22, _small);
            Text(Describe(o), 1262, 411, 354, 370, _desc);

            bool isBought = o.Upgrade.Level > 0, full = o.Upgrade.Level >= o.Upgrade.MaxLevel;
            bool sell = isBought && (full || _hover == o);
            int value;
            if (sell)
            {
                bool buyback = _boughtThisVisit.Contains(o.Name);
                int p = UpgradeShop.SellPrice(o.Upgrade);
                value = buyback ? p : Mathf.RoundToInt(p * UpgradeShop.RefundModifier);
            }
            else value = UpgradeShop.BuyPrice(o.Upgrade);
            Draw(sell ? "venda_icon_metal" : "compra_icon_metal", 1445, 895, 58, 58);
            Text(sell ? "VENDER:" : "COMPRAR:", 1286, 900, 150, 43, _label);
            Text(value.ToString(), 1503, 900, 90, 43, _title, !sell && scrap < value ? new Color(1f, 0.45f, 0.4f) : (Color?)null);
        }

        // ---------------------------------------------------------------- texts

        // The current game kept the upgrade's numbers (GadgetInfo.UpgradesValues, "NAME" + "STAT") but not its texts.
        private static readonly Dictionary<string, string> Stats = new Dictionary<string, string>
        {
            { "COOLDOWN", "Recarga" }, { "RADIUS", "Raio" }, { "IMPULSE", "Impulso" }, { "HPMAX", "Vida máxima" },
            { "EXPLOSION", "Explosão" }, { "SPEEDBOOST", "Velocidade" }, { "HPREPAIR", "Reparo de vida" },
            { "NITROCOOLDOWN", "Recarga do nitro" }, { "DAMAGE", "Dano" }, { "DURATION", "Duração" }, { "RANGE", "Alcance" },
            { "HEAL", "Cura" }, { "SPEED", "Velocidade" }, { "EP", "Energia" }, { "HP", "Vida" }, { "LIFETIME", "Duração" },
        };

        private static string Describe(UpgradeShop.Offer o)
        {
            var lines = new List<string>();
            try
            {
                var values = o.Gadget.Info.UpgradesValues;
                if (values != null)
                    foreach (var v in values)
                    {
                        if (v == null || v.Name == null || !v.Name.StartsWith(o.Name, StringComparison.Ordinal)) continue;
                        string stat = v.Name.Substring(o.Name.Length);
                        string label = Stats.TryGetValue(stat, out label) ? label : Pretty(stat);
                        string nums = v.Values == null ? "" : string.Join(" / ", v.Values.Select(Number).ToArray());
                        lines.Add($"{label}: <color=#53a14f>{nums}</color>");
                    }
            }
            catch { }
            if (lines.Count == 0) lines.Add("Melhoria de " + o.Gadget.Info.Name + ".");
            if (o.Upgrade.Info.ExternalUpgrades != null && o.Upgrade.Info.ExternalUpgrades.Length > 0)
                lines.Add("Também melhora outra habilidade do carro.");
            return string.Join("\n", lines.ToArray());
        }

        private static string Number(float f)
        {
            if (f > 0f && f < 1f) return "+" + Mathf.RoundToInt(f * 100f) + "%";
            if (f < 0f) return f.ToString("0.##");
            return "+" + f.ToString("0.##");
        }

        private static string Pretty(string stat) =>
            stat.Length == 0 ? "Efeito" : stat.Substring(0, 1).ToUpperInvariant() + stat.Substring(1).ToLowerInvariant();
    }
}
