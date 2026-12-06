using System;
using System.Collections.Generic;
using FPVSim.Core;
using FPVSim.Net;
using UnityEngine;
using TMPro;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FPVSim
{
    /// <summary>
    /// World-space menu, pauses the sim. Lasers on both controllers (trigger) or right-hand pinch;
    /// row/column navigation with any stick, D-pad, hat or arrow keys (A/X/Enter ok, B/Y/Backspace back).
    /// Pages are rebuilt on change; the panel height follows the content.
    /// </summary>
    public class VRMenu : MonoBehaviour
    {
        FpvGame game;
        AppSettings S => game.settings;
        Canvas canvas;
        RectTransform content;
        TMP_Text title;
        readonly List<KeyValuePair<TMP_Text, Func<string>>> dyn = new List<KeyValuePair<TMP_Text, Func<string>>>();
        readonly List<Action> dynActs = new List<Action>();
        LineRenderer laser, laserL;
        Transform hitDot, hitDotL;

        class NavRow { public readonly List<VRButton> b = new List<VRButton>(); public bool stepper; }
        readonly List<NavRow> rows = new List<NavRow>();
        int navRow, navCol;
        bool navActive, navHeld;
        float navTimer;
        Action backAction;
        public bool IsOpen { get; private set; }
        Action currentPage;
        float y;
        const float W = 1200f, H = 1150f, Pad = 30f, RowH = 66f;

        // left hand yellow, right hand cyan: beam, hit dot and the highlighted button
        public static readonly Color LeftBeam = new Color(1f, 0.85f, 0.1f, 1f), RightBeam = new Color(0.2f, 0.8f, 1f, 1f);
        static readonly Color LeftHover = new Color(0.78f, 0.6f, 0.02f, 1f), RightHover = new Color(0.05f, 0.5f, 0.8f, 1f),
            NavHover = new Color(0.85f, 0.38f, 0.04f, 1f);   // the stick cursor: orange
        public const int AboveMenu = 200;   // sorting order: hands and beams are drawn after the menu canvas
        BoxCollider panelCollider;

        public static VRMenu Create(FpvGame g)
        {
            var go = new GameObject("Menu");
            var m = go.AddComponent<VRMenu>();
            m.game = g;
            m.Build();
            return m;
        }

        void Build()
        {
            canvas = UiFactory.CreateWorldCanvas("MenuCanvas", transform, new Vector2(W, H), 0.00085f, Layers.UI, true);
            canvas.sortingOrder = 100;
            UiFactory.Panel(canvas.transform, UiFactory.PanelColor);
            title = UiFactory.Label(canvas.transform, "", 44, TextAnchor.UpperLeft, UiFactory.Accent,
                new Vector2(0, 1), new Vector2(1, 1), new Vector2(Pad, -90), new Vector2(-Pad, -20));
            content = UiFactory.Rect("Content", canvas.transform, Vector2.zero, Vector2.one, new Vector2(0, 0), new Vector2(0, -95));

            laser = new GameObject("Laser").AddComponent<LineRenderer>();
            laser.transform.SetParent(transform, false);
            laser.positionCount = 2;
            laser.widthMultiplier = 0.004f;
            laser.useWorldSpace = true;
            laser.sharedMaterial = MaterialLib.OnTop(new Material(MaterialLib.AdditiveColor(RightBeam)) { renderQueue = 4060 });   // the map never hides a beam
            laser.sortingOrder = AboveMenu;
            laser.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            laser.gameObject.layer = Layers.UI;
            hitDot = Prims.Make(PrimitiveType.Sphere, transform, Vector3.zero, Vector3.one * 0.012f, MaterialLib.UnlitColor(RightBeam)).transform;
            { var dr = hitDot.GetComponent<Renderer>(); dr.sharedMaterial = MaterialLib.OnTop(new Material(dr.sharedMaterial) { renderQueue = 4060 }); dr.sortingOrder = AboveMenu; }
            hitDot.gameObject.layer = Layers.UI;
            laserL = Instantiate(laser, transform);
            laserL.name = "Laser L";
            laserL.sharedMaterial = MaterialLib.OnTop(new Material(MaterialLib.AdditiveColor(LeftBeam)) { renderQueue = 4060 });
            laserL.sortingOrder = AboveMenu;
            hitDotL = Instantiate(hitDot.gameObject, transform).transform;
            { var dr = hitDotL.GetComponent<Renderer>(); dr.sharedMaterial = MaterialLib.OnTop(new Material(MaterialLib.UnlitColor(LeftBeam)) { renderQueue = 4060 }); dr.sortingOrder = AboveMenu; }
            // the panel itself stops the beams (they end on its surface, not behind it)
            panelCollider = canvas.gameObject.AddComponent<BoxCollider>();
            panelCollider.isTrigger = true;
            hitDotL.gameObject.layer = Layers.UI;
            SetOpen(false);
            game.rig.Recentered += () => { if (IsOpen) PlaceInFrontOfHead(); };
        }

        // ---------------------------------------------------------------- open / close
        public void ToggleOpen() { SetOpen(!IsOpen); }

        // a click can close the menu in the middle of the laser pass: the other hand's laser would come
        // back on afterwards, so closed = off is enforced every frame
        void HideLasers()
        {
            if (laser.gameObject.activeSelf) laser.gameObject.SetActive(false);
            if (hitDot.gameObject.activeSelf) hitDot.gameObject.SetActive(false);
            if (laserL.gameObject.activeSelf) laserL.gameObject.SetActive(false);
            if (hitDotL.gameObject.activeSelf) hitDotL.gameObject.SetActive(false);
        }

        public void SetOpen(bool open, Action page = null)
        {
            IsOpen = open;
            HandsAndControllers.LabelsVisible = open;
            HandsAndControllers.ButtonLabels = false;
            canvas.gameObject.SetActive(open);
            HideLasers();
            navActive = false; navHeld = true; sideWait = true;   // the input that opened the menu must not act in it
            if (game != null && game.input != null) game.input.GuardFrame = Time.frameCount + 1;
            QuestButtons.Swallow();   // the B / Y that closed the menu must not toggle or tilt afterwards
            if (game != null && game.input != null) game.input.Suspended = open;
            ApplyPause();
            if (game != null && game.view != null) game.view.HideGoggle = open;   // FPV: the black goggle frame would cut the menu
            if (open)
            {
                PlaceInFrontOfHead();
                Show(page ?? PageMain);
            }
            else
            {
                if (game != null && game.input != null)
                {
                    game.input.Setup.Cancel();
                    game.input.Wizard.Cancel();
                    if (game.input.Learner.Running) game.input.Learner.Cancel();
                }
                CloseOsKeyboard();
                if (S != null) S.Save();
            }
        }

        /// <summary>From the camera's world pose, so recenter / FPV rig offsets can not shift it.</summary>
        void PlaceInFrontOfHead()
        {
            var rig = game.rig;
            transform.SetParent(rig.Origin, false);
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;
            transform.localScale = Vector3.one;
            var cam = rig.Cam.transform;
            Vector3 up = rig.Origin.up;
            Vector3 fwd = rig.FlatViewForward();
            float scale = rig.Origin.lossyScale.x;
            var c = canvas.transform;
            c.position = cam.position + (fwd * 0.95f - up * 0.1f) * scale;
            c.rotation = Quaternion.LookRotation(fwd, up);
        }

        // ---------------------------------------------------------------- page building
        void Show(Action page)
        {
            currentPage = page;
            HandsAndControllers.ButtonLabels = false;
            for (int i = content.childCount - 1; i >= 0; i--) Destroy(content.GetChild(i).gameObject);
            dyn.Clear();
            dynActs.Clear();
            rows.Clear();
            backAction = null;
            navRow = navCol = 0;
            wantLive = false;
            y = 10f;
            page();
            var size = new Vector2(W, Mathf.Max(360f, 95f + y + 52f));
            ((RectTransform)canvas.transform).sizeDelta = size;
            if (panelCollider != null) { panelCollider.size = new Vector3(size.x, size.y, 1f); panelCollider.center = Vector3.zero; }
        }

        void Refresh()
        {
            if (currentPage == null) return;
            int r = navRow, c = navCol;
            Show(currentPage);
            navRow = Mathf.Clamp(r, 0, Mathf.Max(rows.Count - 1, 0));
            navCol = c;
        }

        /// <summary>Page heading; the main page uses the small section size (it is a list of sections, not a page).</summary>
        void Title(string t, int size = 44) { title.text = t; title.fontSize = size; }

        void Info(Func<string> f, int lines = 1, int size = 28, Color? col = null)
        {
            float h = 36f * lines + 8f;
            var t = UiFactory.Label(content, f(), size, TextAnchor.UpperLeft, col ?? new Color(0.85f, 0.85f, 0.9f),
                new Vector2(0, 1), new Vector2(1, 1), new Vector2(Pad, -y - h), new Vector2(-Pad, -y));
            dyn.Add(new KeyValuePair<TMP_Text, Func<string>>(t, f));
            y += h + 4f;
        }

        void Buttons(params (string label, Action act)[] items)
        {
            float wAvail = W - 2 * Pad, gap = 12f;
            float bw = (wAvail - gap * (items.Length - 1)) / items.Length;
            var row = new NavRow();
            for (int i = 0; i < items.Length; i++)
            {
                var a = items[i].act;
                row.b.Add(UiFactory.Button(content, items[i].label, new Rect(Pad + i * (bw + gap), y, bw, RowH - 8), () => { a(); }, 28));
            }
            rows.Add(row);
            y += RowH;
        }

        /// <summary>A full-width button that is greyed out while the condition is false.</summary>
        void Gated(Func<bool> on, string label, Action act)
        {
            var row = new NavRow();
            var b = UiFactory.Button(content, label, new Rect(Pad, y, W - 2 * Pad, RowH - 8), () => act(), 28);
            row.b.Add(b);
            rows.Add(row);
            y += RowH;
            b.disabled = !on();
            b.Refresh();
            dynActs.Add(() => { bool ok = on(); if (b.disabled == ok) { b.disabled = !ok; b.Refresh(); } });
        }

        /// <summary>Option that is switched through (mode, preset): arrows. Numeric value: plus and minus. On / off: a switch.</summary>
        void Cycle(string label, Func<string> value, Action dec, Action inc) => Stepper(label, value, dec, inc, true);

        void Stepper(string label, Func<string> value, Action dec, Action inc, bool cycle = false)
        {
            var t = UiFactory.Label(content, "", 30, TextAnchor.MiddleLeft, Color.white,
                new Vector2(0, 1), new Vector2(1, 1), new Vector2(Pad, -y - RowH + 8), new Vector2(-260, -y));
            Func<string> f = () => label + ":  " + value();
            t.text = f();
            dyn.Add(new KeyValuePair<TMP_Text, Func<string>>(t, f));
            var row = new NavRow { stepper = true };
            row.b.Add(UiFactory.Button(content, cycle ? "<" : "-", new Rect(W - Pad - 230, y, 105, RowH - 8), () => { dec(); }, 40));
            row.b.Add(UiFactory.Button(content, cycle ? ">" : "+", new Rect(W - Pad - 110, y, 105, RowH - 8), () => { inc(); }, 40));
            rows.Add(row);
            y += RowH;
        }

        /// <summary>On / off: a switch whose knob slides from left (off) to right (on, green track).</summary>
        void Toggle(string label, Func<bool> get, Action<bool> set)
        {
            UiFactory.Label(content, label, 30, TextAnchor.MiddleLeft, Color.white,
                new Vector2(0, 1), new Vector2(1, 1), new Vector2(Pad, -y - RowH + 8), new Vector2(-260, -y));
            const float w = 225f, k = RowH - 22f, inset = 7f;
            var b = UiFactory.Button(content, "", new Rect(W - Pad - 230, y, w, RowH - 8), () => set(!get()), 28);
            var knob = UiFactory.Rect("Knob", b.transform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), Vector2.zero, Vector2.zero);
            knob.sizeDelta = new Vector2(k * 1.6f, k);
            var ki = knob.gameObject.AddComponent<Image>(); ki.material = MaterialLib.UIOverlay;
            float xOff = inset + k * 0.8f, xOn = w - inset - k * 0.8f;
            bool on0 = get();
            knob.anchoredPosition = new Vector2(on0 ? xOn : xOff, 0f);
            dynActs.Add(() =>
            {
                bool on = get();
                if (b.highlighted != on) { b.highlighted = on; b.Refresh(); }
                ki.color = on ? Color.white : new Color(0.62f, 0.65f, 0.7f, 1f);
                float x = Mathf.MoveTowards(knob.anchoredPosition.x, on ? xOn : xOff, (xOn - xOff) * 6f * Time.unscaledDeltaTime);   // ~0.17 s across
                if (!Mathf.Approximately(x, knob.anchoredPosition.x)) knob.anchoredPosition = new Vector2(x, 0f);
            });
            var row = new NavRow();
            row.b.Add(b);
            rows.Add(row);
            y += RowH;
        }

        void Back(Action to = null)
        {
            Action go = () => Show(to ?? PageMain);
            Buttons(("< Zurück", go));
            backAction = go;
        }

        static float Step(float v, float d, float min, float max) { return Mathf.Clamp(Mathf.Round((v + d) * 1000f) / 1000f, min, max); }

        // ---------------------------------------------------------------- pages
        void PageMain()
        {
            var v = game.view;
            var mp = NetworkManager.Instance;
            mpShownInSession = mp != null && mp.Session != null;
            if (mp != null && mp.Session != null)   // a game is running: say so where you can't miss it
            {
                Title("Mehrspieler läuft");
                Info(() => mp.Session == null ? "Beendet" : (mp.Session.IsHost ? "Du hostest " : mp.Waiting ? "Verbinde ... " : "Du spielst mit · ") +
                                                           NetConst.ModeName(mp.Session.Mode) + " · " + mp.Session.Status +
                                                           (mp.Session.IsHost ? "\n" + AddressText(mp) : ""), 3, 30, UiFactory.Accent);
                Buttons((mp.Session.IsHost ? "Host beenden" : "Spiel verlassen", () => { mp.Shutdown(); Refresh(); }));   // the rest: "Mehrspieler" below
                Info(() => "Umgebung", 1, 24, UiFactory.Accent);
            }
            else Title("Umgebung", 24);
            // the current world / view: "> name <" (one line: the text shrinks to fit instead of breaking the line)
            var worlds = new (string, Action)[WorldBuilder.Ids.Length];
            int curWorld = -1;
            for (int i = 0; i < worlds.Length; i++)
            {
                string id = WorldBuilder.Ids[i];
                if (v.World == id) curWorld = i;
                worlds[i] = ((v.World == id ? "> " : "") + WorldBuilder.Name(id) + (v.World == id ? " <" : ""),
                             () => { if (v.World == id) { SetOpen(false); return; } Choose(() => game.SetWorld(id)); });
            }
            Buttons(worlds);
            MarkInLastRow(curWorld);
            Info(() => "Ansicht", 1, 24, UiFactory.Accent);
            // the screen exists in mixed reality only: greyed out in the virtual worlds (not left out)
            Buttons(ViewButton("LOS", ViewKind.Los, false), ViewButton("Leinwand 2D", ViewKind.Screen, false),
                    ViewButton("Leinwand 3D", ViewKind.Screen, true), ViewButton("FPV", ViewKind.Fpv, false));
            MarkInLastRow(v.View == ViewKind.Los ? 0 : v.View == ViewKind.Fpv ? 3 : S.screen3D ? 2 : 1);
            GateLastRow(new Func<bool>[] { () => true, () => game.view.IsRoom, () => game.view.IsRoom, () => true });
            Info(() => "Strecken   ·   " + game.race.MenuStatus, 1, 24, UiFactory.Accent);
            GatedButtons((() => game.race.HasTrack, "Strecke speichern", SaveCurrent),
                         (() => true, "Strecke laden", () => { selected = null; Show(PageLoad); }),
                         (() => game.race.Track != null, "Zurücksetzen", () => Show(PageReset)));
            y += 6;
            Buttons(("Steuerung", () => { inspect = null; Show(PageInput); }), ("Fluggefühl", () => Show(PageFeel)), ("Einstellungen", () => Show(PageSettings)),
                    ("Mehrspieler", OpenMultiplayer));
        }

        // ---------------------------------------------------------------- multiplayer
        // The network part only exists from here on: opening this page creates it, leaving it without a game removes it.
        bool mpShownInSession;
        string addrDraft = "";

        void OpenMultiplayer()
        {
            var nm = NetworkManager.Ensure(game);
            if (nm.Session == null) nm.StartListening();
            Show(PageMultiplayer);
        }

        void PageMultiplayer()
        {
            var nm = NetworkManager.Instance;
            if (nm == null) { Show(PageMain); return; }
            Title("Mehrspieler");
            bool inSession = nm.Session != null;
            mpShownInSession = inSession;
            if (!inSession)
            {
                Info(() => nm.Note.Length > 0 ? nm.Note : "Gespielt wird deine offene Welt mit ihrer Strecke.", 1, 24);
                Gated(() => game.race.Finished, "Rennen hosten", () => HostNow(nm, NetMode.Race));
                Buttons(("Combat hosten", () => HostNow(nm, NetMode.CombatRace)));
                Gated(() => CtfWorld, "Touchdown hosten", () => { if (game.race.HasTrack) Show(PageCtfWarn); else HostNow(nm, NetMode.Combat); });
                Info(() => (game.race.Finished ? "" : "Rennen: erst eine Strecke fertig bauen oder laden.  ") +
                           (CtfWorld ? "" : "Touchdown: eine virtuelle Welt wählen."), 1, 22);
                Buttons(("Spiel beitreten", () => Show(PageAddress)));
                Info(() => "Im WLAN gefunden", 1, 24, UiFactory.Accent);
                for (int i = 0; i < 3; i++)
                {
                    int k = i;
                    SlotButton(() => FoundLabel(nm, k), () => k < nm.Found.Count, () => { var g = nm.Found[k]; JoinGuarded(g.endPoint); });
                }
                string pn = NetConst.CleanName(S.playerName);
                Buttons((pn.Length > 0 ? pn : "Spielername", OpenPlayerName));   // shows your name once you set one
            }
            else
            {
                if (nm.Session.IsHost)
                {
                    Info(() => "Du hostest · " + nm.Session.Status, 1, 30, UiFactory.Accent);
                    Info(() => AddressText(nm), 2, 34, UiFactory.Accent);
                    Info(() => "Mitspieler tippen diese Adresse ein (Internet: der Router muss UDP " + NetConst.Port + " durchlassen).", 1, 22);
                }
                else Info(() => nm.Waiting ? "Verbinde mit dem Host ..." : "Du bist Mitspieler", 1, 30, UiFactory.Accent);
                Info(() => string.Join("\n", nm.Lines()), 5, 24);
                if (nm.Session.IsHost)
                    Buttons(("Adresse kopieren", () => { try { GUIUtility.systemCopyBuffer = FirstAddress(nm); game.race.Flash("Adresse kopiert"); } catch (Exception) { } }),
                            ("Host beenden", () => { nm.Leave("Host beendet"); nm.StartListening(); Refresh(); }));
                else Buttons(("Spiel verlassen", () => { nm.Leave("Verlassen"); nm.StartListening(); Refresh(); }));
            }
            Action back = () =>
            {
                if (NetworkManager.Instance != null && NetworkManager.Instance.Session == null) NetworkManager.Instance.Shutdown();   // single player again, no network
                Show(PageMain);
            };
            Buttons(("< Zurück", back));
            backAction = back;
        }

        // ---------------------------------------------------------------- text input (player name, track name)
        // A small window: its title, the text field and "< Zurück". The headset's keyboard opens with it at once; what
        // you type shows in the field, the keyboard's confirm takes it and closes the window. The field opens the
        // keyboard again if it was closed; "Zurück" leaves without changing anything (also if no keyboard came up).
        TouchScreenKeyboard osKeyboard;
        string inputTitle, inputDraft = "";
        int inputMax;
        Func<string, string> inputClean;
        Func<string> inputNote;
        Action<string> inputDone;
        Action inputBack;

        void OpenTextInput(string title, string start, int max, Func<string, string> clean, Func<string> note, Action<string> done, Action back)
        {
            inputTitle = title; inputDraft = clean(start); inputMax = max; inputClean = clean; inputNote = note;
            inputDone = done; inputBack = back;
            Show(PageTextInput);
        }

        void PageTextInput()
        {
            Title(inputTitle);
            var row = new NavRow();
            var field = UiFactory.Button(content, "", new Rect(Pad, y, W - 2 * Pad, RowH - 8), OpenOsKeyboard, 30);
            row.b.Add(field);
            rows.Add(row);
            y += RowH;
            Func<string> text = () => inputDraft.Length > 0 ? inputDraft : "<color=#6E7480>" + inputTitle + "</color>";
            field.label.text = text();
            dyn.Add(new KeyValuePair<TMP_Text, Func<string>>(field.label, text));
            if (inputNote != null) Info(inputNote, 1, 24, UiFactory.Accent);
            Action back = () => { CloseOsKeyboard(); inputBack(); };
            Buttons(("< Zurück", back));
            backAction = back;
            OpenOsKeyboard();
        }

        void OpenOsKeyboard()
        {
            if (osKeyboard != null) return;
            try { osKeyboard = TouchScreenKeyboard.Open(inputDraft, TouchScreenKeyboardType.Default, false, false, false, false, inputTitle, inputMax); }
            catch (Exception e) { osKeyboard = null; QuestLog.Mark("Systemtastatur nicht verfügbar: " + e.Message); }
        }

        /// <summary>Every frame while the menu is open: the field follows the keyboard; its confirm takes the text.
        /// While it is up, our hands and beams step aside (it brings its own) - they fought over the pointing.</summary>
        void PollOsKeyboard()
        {
            bool up = osKeyboard != null && osKeyboard.status == TouchScreenKeyboard.Status.Visible;
            HandsAndControllers.SystemOverlay = up;
            if (osKeyboard == null) return;
            if (up) { inputDraft = inputClean(osKeyboard.text); return; }
            bool done = osKeyboard.status == TouchScreenKeyboard.Status.Done;
            if (done) inputDraft = inputClean(osKeyboard.text);
            osKeyboard = null;   // closed without confirming: the window stays, the field opens it again
            if (done) { CloseOsKeyboard(); inputDone(inputDraft); }
        }

        void CloseOsKeyboard()
        {
            if (osKeyboard != null) { try { osKeyboard.active = false; } catch (Exception) { } }
            osKeyboard = null;
            HandsAndControllers.SystemOverlay = false;
        }

        // Empty = automatic ("Pilot NN"); a name already taken in the game becomes that too.
        void OpenPlayerName() => OpenTextInput("Spielername", S.playerName, NetConst.MaxName, NetConst.CleanName, null,
            n => { S.playerName = n; S.Save(); Show(PageMultiplayer); }, () => Show(PageMultiplayer));

        /// <summary>Joined a host's voxel room: it does not match your real room (each headset has its own zero point).
        /// Show it as a virtual world (no passthrough, voxels also in LOS) or keep mixed reality?</summary>
        public void AskRoomLook()
        {
            if (!IsOpen) SetOpen(true);
            Show(PageRoomLook);
        }

        void PageRoomLook()
        {
            Title("Raum des Hosts");
            Info(() => "Er passt nicht zu deinem echten Raum. Als virtuelle Welt zeigen (ohne Passthrough, die Voxel auch im LOS)?", 2, 24);
            Action mr = () => { game.view.RoomVirtual = false; SetOpen(false); };
            Buttons(("Als virtuelle Welt", () => { game.view.RoomVirtual = true; SetOpen(false); }), ("Mixed Reality", mr));
            backAction = mr;
        }

        /// <summary>Capture the flag needs a world with a combat layout (the virtual worlds, not your room).</summary>
        bool CtfWorld => game.view.World != "room";

        /// <summary>Capture the flag plays without a track: the open one goes, so say so first.</summary>
        void PageCtfWarn()
        {
            var nm = NetworkManager.Instance;
            if (nm == null) { Show(PageMain); return; }
            Title("Strecke geht verloren");
            bool saved = game.race.Saved && !Unsaved;
            Info(() => "Touchdown spielt ohne Strecke: die offene Strecke wird entfernt." +
                       (saved ? "\nGespeichert als „" + game.race.Track.name + "“ – sie bleibt in der Liste." : ""), 2, 26, UiFactory.Accent);
            if (!saved)
                Buttons(("Speichern und hosten", () => { game.race.OnPilotReset(); OpenNameTrack(() => HostNow(nm, NetMode.Combat), PageCtfWarn); }),
                        ("Verwerfen und hosten", () => HostNow(nm, NetMode.Combat)));
            else Buttons(("Hosten", () => HostNow(nm, NetMode.Combat)));
            Buttons(("Abbrechen", () => Show(PageMultiplayer)));
            backAction = () => Show(PageMultiplayer);
        }

        void HostNow(NetworkManager nm, NetMode mode)
        {
            nm.Host(mode);
            if (nm.Session != null) Show(PageHosted); else Refresh();
        }

        /// <summary>Right after hosting: your address, big. The menu button (or "Schließen") closes it and you fly.</summary>
        void PageHosted()
        {
            var nm = NetworkManager.Instance;
            if (nm == null || nm.Session == null) { Show(PageMultiplayer); return; }
            Title("Spiel läuft · " + NetConst.ModeName(nm.Session.Mode));
            Info(() => "Deine Adresse für die Mitspieler:", 1, 28);
            Info(() => AddressText(nm), 2, 40, UiFactory.Accent);
            Info(() => nm.Session != null ? nm.Session.Status : "Beendet", 1, 26);
            Info(() => "Internet: der Router muss UDP " + NetConst.Port + " durchlassen.  Menütaste schließt.", 1, 22);
            Buttons(("Schließen", () => SetOpen(false)), ("Adresse kopieren", () => { try { GUIUtility.systemCopyBuffer = FirstAddress(nm); game.race.Flash("Adresse kopiert"); } catch (Exception) { } }),
                    ("Host beenden", () => { nm.Leave("Host beendet"); nm.StartListening(); Show(PageMultiplayer); }));
            backAction = () => Show(PageMultiplayer);
        }

        static string FoundLabel(NetworkManager nm, int k)
        {
            if (k >= nm.Found.Count) return k == 0 ? "(suche ...)" : "–";
            var g = nm.Found[k];
            return g.name + "  ·  " + NetConst.ModeName(g.mode) + "  ·  " + g.players + "/" + NetConst.MaxFor(g.mode);
        }

        // the interface list is not free to read: refresh it every 2 s, not with every text update
        static List<string> addrCache = new List<string>();
        static float addrAt = -10f;

        static List<string> Addresses(NetworkManager nm)
        {
            if (Time.unscaledTime - addrAt > 2f)
            {
                addrAt = Time.unscaledTime;
                addrCache = NetAddress.Local(nm.Session != null ? nm.Session.Port : NetConst.Port);
            }
            return addrCache;
        }

        /// <summary>Internet (IPv6) first, LAN (IPv4) second; what is copied is the internet one if there is one.</summary>
        static string FirstAddress(NetworkManager nm)
        {
            var all = Addresses(nm);
            return all.Count > 0 ? all[0] : "keine Netzwerkverbindung";
        }

        static string AddressText(NetworkManager nm)
        {
            string v6 = null, v4 = null;
            foreach (var a in Addresses(nm))
            {
                if (a.StartsWith("[")) { if (v6 == null) v6 = a; }
                else if (v4 == null) v4 = a;
            }
            if (v6 == null && v4 == null) return "Deine Adresse:  keine Netzwerkverbindung";
            return "Internet:  " + (v6 ?? "keine IPv6") + "\nWLAN:  " + (v4 ?? "–");
        }

        /// <summary>A full-width button whose text and availability follow the given functions.</summary>
        void SlotButton(Func<string> label, Func<bool> on, Action act)
        {
            var row = new NavRow();
            var b = UiFactory.Button(content, label(), new Rect(Pad, y, W - 2 * Pad, RowH - 8), () => { if (on()) act(); }, 26);
            row.b.Add(b);
            rows.Add(row);
            y += RowH;
            b.disabled = !on(); b.Refresh();
            dynActs.Add(() =>
            {
                string t = label();
                if (b.label != null && b.label.text != t) b.label.text = t;
                bool ok = on();
                if (b.disabled == ok) { b.disabled = !ok; b.Refresh(); }
            });
        }

        void PageAddress()
        {
            Title("Host-Adresse");
            Info(() => "Adresse:  " + addrDraft + "_" + (addrDraft.Length > 0 && !NetAddress.TryParse(addrDraft, out _) ? "   (unvollständig)" : ""), 1, 28, UiFactory.Accent);
            AddrRow("0123456789");
            AddrRow("abcdef:.[]");
            Buttons(("Einfügen", () => { try { addrDraft = (GUIUtility.systemCopyBuffer ?? "").Trim(); } catch (Exception) { } }),
                    ("Weg", () => { if (addrDraft.Length > 0) addrDraft = addrDraft.Substring(0, addrDraft.Length - 1); }),
                    ("Leeren", () => addrDraft = ""));
            Gated(() => NetAddress.TryParse(addrDraft, out _), "Beitreten", () => { if (NetAddress.TryParse(addrDraft, out var ep)) JoinGuarded(ep); });
            Back(PageMultiplayer);
        }

        void AddrRow(string keys)
        {
            var items = new (string, Action)[keys.Length];
            for (int i = 0; i < keys.Length; i++) { char c = keys[i]; items[i] = (c.ToString(), () => { if (addrDraft.Length < 60) addrDraft += c; }); }
            Buttons(items);
        }

        /// <summary>The host's track replaces your working track: an unsaved one is offered for saving first.</summary>
        void JoinGuarded(System.Net.IPEndPoint ep)
        {
            Action go = () => NetworkManager.Ensure(game).Join(ep);
            if (Unsaved) { askBack = PageMultiplayer; pendingLoad = go; Show(PageAskSave); return; }
            go();
            Show(PageMultiplayer);
        }

        /// <summary>A row of buttons, each greyed out while its condition is false (the layout never changes).</summary>
        void GatedButtons(params (Func<bool> on, string label, Action act)[] items)
        {
            var plain = new (string, Action)[items.Length];
            for (int i = 0; i < items.Length; i++) { var it = items[i]; plain[i] = (it.label, () => { if (it.on()) it.act(); }); }
            Buttons(plain);
            GateLastRow(items.Length == 0 ? null : Array.ConvertAll(items, it => it.on));
        }

        /// <summary>Greys out the buttons of the row just added (one condition per button, or one for all).</summary>
        void GateLastRow(Func<bool>[] on)
        {
            if (on == null || rows.Count == 0) return;
            var row = rows[rows.Count - 1];
            for (int i = 0; i < row.b.Count; i++)
            {
                var btn = row.b[i];
                var f = on[Mathf.Min(i, on.Length - 1)];
                btn.disabled = !f(); btn.Refresh();
                dynActs.Add(() => { bool ok = f(); if (btn.disabled == ok) { btn.disabled = !ok; btn.Refresh(); } });
            }
        }

        bool Unsaved => game.race.UnsavedFinished || (game.race.HasTrack && !game.race.Saved);

        void SaveCurrent()
        {
            if (game.race.Saved) Show(PageConfirmOverwrite);
            else OpenNameTrack(null, PageMain);
        }

        void PageConfirmOverwrite()
        {
            Title("„" + game.race.Track.name + "“ überschreiben?");
            Info(() => "Ersetzt die gespeicherte Version.", 1, 26, UiFactory.Accent);
            Buttons(("Überschreiben", () => { game.SaveTrackAs(game.race.Track.name); Show(PageMain); }),
                    ("Abbrechen", () => Show(PageMain)));
            backAction = () => Show(PageMain);
        }

        void PageReset()
        {
            Title("Zurücksetzen");
            Buttons(("Alles zurücksetzen", () => Choose(() => game.ResetToStandard())));
            Buttons(("Startplattform zurücksetzen", () => { game.RealignStartPad(); SetOpen(false); }));
            Buttons(("Abbrechen", () => Show(PageMain)));
            backAction = () => Show(PageMain);
        }

        TrackData selected;

        void PageLoad()
        {
            Title("Strecke laden");
            var list = TrackStore.ListAll();
            if (list.Count == 0) Info(() => "Noch keine Strecken gespeichert", 1, 24);
            TrackRows(list, t => { selected = t; Refresh(); });
            y += 6;
            GatedButtons((() => true, "< Zurück", () => Show(PageMain)),
                         (() => selected != null, "Strecke laden", () => { var t = selected; Choose(() => game.LoadSavedTrack(t)); }),
                         (() => selected != null, "Strecke löschen", () => Show(PageConfirmDelete)));
            backAction = () => Show(PageMain);
        }

        void PageConfirmDelete()
        {
            if (selected == null) { Show(PageLoad); return; }
            Title("„" + selected.name + "“ löschen?");
            Info(() => "Die gerade geöffnete Strecke bleibt erhalten.", 1, 24, UiFactory.Accent);
            Buttons(("Löschen", () =>
            {
                var t = selected;
                var cur = game.race.Track;
                TrackStore.Delete(t);
                if (cur != null && cur.environment == t.environment && cur.name == t.name) game.race.ForgetName();
                selected = null;
                Show(PageLoad);
            }), ("Abbrechen", () => Show(PageLoad)));
            backAction = () => Show(PageLoad);
        }

        (string, Action) ViewButton(string label, ViewKind k, bool screen3D)
        {
            bool cur = game.view.View == k && (k != ViewKind.Screen || S.screen3D == screen3D);
            // a screen that is already open is not closed again: it is put back in front of you
            if (cur && k == ViewKind.Screen)
                return ("> " + label + " <", () => { game.view.RecenterScreen(); SetOpen(false); });
            return ((cur ? "> " : "") + label + (cur ? " <" : ""), () => { game.SetView(k, screen3D); SetOpen(false); });   // greyed out where it is not possible
        }

        /// <summary>The marked current choice in the row just added ("> name <"): kept on one line - the text gets a
        /// little smaller if it does not fit ("> Mixed Reality <" broke into two lines).</summary>
        void MarkInLastRow(int index)
        {
            if (rows.Count == 0) return;
            var row = rows[rows.Count - 1];
            if (index < 0 || index >= row.b.Count || row.b[index].label == null) return;
            var t = row.b[index].label;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.fontSizeMax = t.fontSize;
            t.fontSizeMin = Mathf.Max(14f, t.fontSize * 0.6f);
            t.enableAutoSizing = true;
        }

        Action pendingLoad;
        Action askBack;

        /// <summary>Saved tracks, two per row; picking one runs the given action.</summary>
        void TrackRows(List<TrackData> list, Action<TrackData> pick)
        {
            string L(TrackData t)
            {
                bool sel = selected != null && selected.environment == t.environment && selected.name == t.name;
                return (sel ? "> " : "") + Label(t) + (sel ? " <" : "");
            }
            for (int i = 0; i < list.Count; i += 2)
            {
                var a = list[i];
                if (i + 1 < list.Count)
                {
                    var b = list[i + 1];
                    Buttons((L(a), () => pick(a)), (L(b), () => pick(b)));
                }
                else Buttons((L(a), () => pick(a)));
            }
        }

        static string Label(TrackData t)
        {
            string kind = t.kind == RaceMode.Endless ? "Endlos" : t.kind == RaceMode.Normal ? "Normal" : "ungelernt";
            return WorldBuilder.Name(t.environment) + ": " + t.name + "  (" + kind + ", " + t.gates.Count + " Tore)";
        }

        void Choose(Action act)
        {
            if (NetworkManager.LocksBuilding) { game.race.Flash("Im Mehrspieler gesperrt – erst das Spiel verlassen"); return; }
            if (Unsaved) { askBack = currentPage; pendingLoad = act; Show(PageAskSave); return; }
            act();
            SetOpen(false);
        }

        void PageAskSave()
        {
            Title("Strecke nicht gespeichert");
            Info(() => "Ohne Speichern geht sie verloren.", 1, 26, UiFactory.Accent);
            Buttons(("Speichern", () => { game.race.OnPilotReset(); OpenNameTrack(() => { pendingLoad?.Invoke(); SetOpen(false); }, askBack); }),
                    ("Verwerfen", () => { game.race.OnPilotReset(); pendingLoad?.Invoke(); SetOpen(false); }),
                    ("Abbrechen", () => Show(askBack ?? PageMain)));
            backAction = () => Show(askBack ?? PageMain);
        }

        // ---- naming a track: the headset's keyboard (empty = a suggested name)
        void OpenNameTrack(Action after, Action back)
        {
            string env = game.race.Track.environment;
            OpenTextInput("Strecke benennen", TrackStore.SuggestName(env), TrackStore.MaxName, CleanTrackName,
                () => TrackStore.Exists(env, inputDraft.Trim()) ? "Ersetzt die gespeicherte Strecke." : "",
                n => { game.SaveTrackAs(n); if (after != null) after(); else Show(back ?? PageMain); },
                () => Show(back ?? PageMain));
        }

        static string CleanTrackName(string n)
        {
            n = (n ?? "").Replace("\n", " ");
            return n.Length > TrackStore.MaxName ? n.Substring(0, TrackStore.MaxName) : n;
        }

        void PageSettings()
        {
            Title("Einstellungen");
            Stepper("Kamerawinkel", () => game.drone.CameraUptilt.ToString("0") + "°",
                () => { S.uptiltOffset = Step(S.uptiltOffset, -5, -40, 50); game.drone.SetUptiltOffset(S.uptiltOffset); },
                () => { S.uptiltOffset = Step(S.uptiltOffset, 5, -40, 50); game.drone.SetUptiltOffset(S.uptiltOffset); });
            Toggle("OSD-Anzeige", () => S.showOsd, v => S.showOsd = v);
            Toggle("Fadenkreuz", () => S.showReticle, v => S.showReticle = v);
            Stepper("Leinwand-Sichtfeld", () => S.screenFov.ToString("0") + "°",
                () => { S.screenFov = Step(S.screenFov, -5, 60, 150); game.view.UpdateFpvCamFov(); game.view.ApplyOsdPlacement(); },
                () => { S.screenFov = Step(S.screenFov, 5, 60, 150); game.view.UpdateFpvCamFov(); game.view.ApplyOsdPlacement(); });
            Toggle("FPV: Blick fest (wie Brille)", () => S.fpvLookFixed, v => S.fpvLookFixed = v);
            Stepper("FPV-Bildgröße", () => S.fpvView >= 109f ? "voll" : S.fpvView.ToString("0") + "°",
                () => { S.fpvView = Step(S.fpvView, -5, 40, 110); if (game.view.View == ViewKind.Fpv) game.view.RefreshSky(); },
                () => { S.fpvView = Step(S.fpvView, 5, 40, 110); if (game.view.View == ViewKind.Fpv) game.view.RefreshSky(); });
            Toggle("Combat: Wand-Netz folgt dem Blick", () => S.barrierFollow, v => S.barrierFollow = v);
            Toggle("Ghost der Bestrunde", () => S.ghost, v => { S.ghost = v; game.race.OnQuadChanged(); });
            Stepper("Robustheit", () => S.crashToughness.ToString("0.0") + "x  (~" +
                        Mathf.RoundToInt(CrashModel.BreakSpeed(game.drone.Preset.id, S.crashToughness) * 3.6f) + " km/h)",
                () => S.crashToughness = Step(S.crashToughness, -0.1f, 0.5f, 2.5f),
                () => S.crashToughness = Step(S.crashToughness, 0.1f, 0.5f, 2.5f));
            Cycle("Bildwiederholrate", () => S.refreshRate + " Hz", () => CycleHz(-1), () => CycleHz(1));
            Stepper("Lautstärke", () => Mathf.RoundToInt(S.volume * 100) + "%", () => SetVol(-0.1f), () => SetVol(0.1f));
            Toggle("Raum-Kollision (Scan)", () => S.roomCollision, v => { if (!game.view.IsRoom) return; S.roomCollision = v; game.room.SetCollision(v); game.view.RefreshSky(); S.Save(); });
            GateLastRow(new Func<bool>[] { () => game.view.IsRoom });
            Buttons(("Alles auf Standard", () =>
            {
                S.ResetToDefaults();
                game.drone.ApplyTuning();
                game.drone.SetUptiltOffset(S.uptiltOffset);
                game.ApplyGraphics();
                game.room.SetCollision(S.roomCollision);
                game.view.RefreshSky();
                game.SetWorld(S.world);
                game.race.Flash("Einstellungen zurückgesetzt");
                Refresh();
            }));
            Back();
        }

        /// <summary>Input section picked by hand in the Steuerung menu (null = the automatically detected one).</summary>
        InputSource? inspect;

        void PageInput()
        {
            Title("Steuerung");
            var auto = Target();
            var target = inspect ?? auto;
            Info(() => "Aktive Steuerung: " + (game.input.Active != null ? game.input.Active.Name : "–"), 1, 24, UiFactory.Accent);
            (string, Action) Src(string label, InputSource k) =>
                ((target == k ? "> " : "") + label + (target == k ? " <" : ""), () => { inspect = k; Show(PageInput); });
            Buttons(Src("Quest-Controller", InputSource.QuestSticks), Src("Hand-Tracking", InputSource.Hands));
            Buttons(Src("RC-Sender", InputSource.RcTransmitter), Src("Bluetooth-Gamepad", InputSource.Gamepad));
            y += 6;
            HandsAndControllers.ButtonLabels = target == InputSource.QuestSticks;

            switch (target)
            {
                case InputSource.Hands:
                    Info(() => "Stick-Pads neu setzen: nicht gearmt beide Handflächen nach oben drehen.", 1, 24);
                    Stepper("Pad-Größe", () => Mathf.RoundToInt(S.handRange.x * 200f) + " cm", () => SetPadSize(-0.02f), () => SetPadSize(0.02f));
                    break;
                case InputSource.QuestSticks:
                    StickWidget();
                    Info(() => S.questTilt ? "Sticks und Kippen zusammen.  Links: Gas / Yaw   Rechts: Pitch / Roll   Linken Stick drücken: Neigung nullen"
                                           : "Links: Gas / Yaw   Rechts: Pitch / Roll", 2, 24, UiFactory.Accent);
                    Toggle("Neigungssteuerung", () => S.questTilt, v => { S.questTilt = v; if (v) game.input.Sticks.Calibrate(); S.Save(); Refresh(); });
                    if (S.questTilt)
                        Stepper("Vollausschlag bei", () => S.tiltMaxDeg.ToString("0") + "° Neigung", () => S.tiltMaxDeg = Step(S.tiltMaxDeg, -5, 10, 80), () => S.tiltMaxDeg = Step(S.tiltMaxDeg, 5, 10, 80));
                    break;
                case InputSource.Gamepad:
                    Info(() => (game.input.Pad.Available ? "Verbunden: " + Gamepad.current.displayName : "Kein Gamepad verbunden") +
                               (bluetoothMsg.Length > 0 ? "\n" + bluetoothMsg : ""), 2, 24, UiFactory.Accent);
                    Buttons(("Bluetooth koppeln", () => OpenBluetoothSettings()), ("Sticks einlernen", () => { lastRunner = 2; setupMsg = game.input.StartPadSetup(); }),
                            ("Standard-Sticks", () => { game.input.Setup.Cancel(); S.calPad = new StickCal(); S.Save(); lastRunner = 0; setupMsg = "Standardbelegung wieder aktiv."; }),
                            ("Tasten zuweisen", () => Show(PageBindings)));
                    SetupInfo();
                    StickWidget();
                    break;
                default:
                    Info(() =>
                    {
                        var dev = game.input.Rc.FindDevice();
                        return (dev != null ? "Verbunden: " + dev.displayName : "Kein RC-Sender verbunden") +
                               (bluetoothMsg.Length > 0 ? "\n" + bluetoothMsg : "");
                    }, 2, 24, UiFactory.Accent);
                    Buttons(("Bluetooth koppeln", () => OpenBluetoothSettings()), ("Sticks einlernen", () => { lastRunner = 1; setupMsg = game.input.StartRcSetup(); }),
                            ("Standard-Sticks", () => { game.input.Wizard.Cancel(); S.rc.ResetSticks(); S.Save(); lastRunner = 0; setupMsg = "Standardbelegung wieder aktiv."; }),
                            ("Tasten zuweisen", () => Show(PageBindings)));
                    SetupInfo();
                    StickWidget();
                    RawSignals();
                    break;
            }
            Back();
        }

        void SetPadSize(float d)
        {
            float v = Step(S.handRange.x, d, 0.08f, 0.30f);
            S.handRange = new Vector4(v, v, v, v);
            S.Save();
        }

        /// <summary>Progress of the running stick setup (gamepad or radio).</summary>
        void SetupInfo()
        {
            Info(() =>
            {
                var w = game.input.Wizard; var su = game.input.Setup;
                string msg; float prog = 0f; bool run = false;
                if (w.Running) { lastRunner = 1; msg = w.Message; prog = w.Progress; run = true; }
                else if (su.Running) { lastRunner = 2; msg = su.Message; prog = su.Progress; run = true; }
                else msg = lastRunner == 1 ? w.Message : lastRunner == 2 ? su.Message : setupMsg;
                if (string.IsNullOrEmpty(msg)) msg = "";
                int n = Mathf.RoundToInt(prog * 20);
                return msg + (run ? "\n[" + new string('#', n) + new string('.', 20 - n) + "]" : "");
            }, 5, 24, UiFactory.Accent);
        }

        /// <summary>The section that matches the automatically detected input.</summary>
        InputSource Target()
        {
            var a = game.input.Active;
            if (a == game.input.Hands) return InputSource.Hands;
            if (a == game.input.Pad) return InputSource.Gamepad;
            if (a == game.input.Rc) return InputSource.RcTransmitter;
            return InputSource.QuestSticks;
        }

        string setupMsg = "";
        int lastRunner;   // 0 none, 1 RC wizard, 2 setup wizard


        string bluetoothMsg = "";

        void OpenBluetoothSettings()
        {
            bluetoothMsg = "Falls nichts aufgeht: Quest-Einstellungen > Geräte > Bluetooth > Koppeln.";
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var up = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var act = up.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var intent = new AndroidJavaObject("android.content.Intent", "android.settings.BLUETOOTH_SETTINGS"))
                {
                    intent.Call<AndroidJavaObject>("addFlags", 0x10000000);   // FLAG_ACTIVITY_NEW_TASK
                    act.Call("startActivity", intent);
                }
            }
            catch (Exception e) { bluetoothMsg = "Bluetooth-Einstellungen nicht direkt erreichbar (" + e.GetType().Name + ").\nQuest-Einstellungen > Geräte > Bluetooth > Koppeln."; }
#endif
        }

        /// <summary>Raw stick positions of the active device (lx, ly, rx, ry), for the live check.</summary>
        Vector4 RawSticks()
        {
            var a = game.input.Active;
            var rig = game.rig;
            if (a == game.input.Hands) return game.input.Hands.Sticks;
            if (a == game.input.Sticks) return game.input.Sticks.Preview();   // sticks, plus the tilt when it is on
            var g = UnityEngine.InputSystem.Gamepad.current;
            if (a == game.input.Pad && g != null)
            {
                var l = g.leftStick.ReadValue(); var r = g.rightStick.ReadValue();
                return new Vector4(l.x, l.y, r.x, r.y);
            }
            if (a == game.input.Rc)
            {
                var d = game.input.Rc.FindDevice();
                var c = S.rc;
                if (d != null)
                    return new Vector4(RcHidInput.ReadMapped(d, c.yaw, true), RcHidInput.ReadMapped(d, c.throttle, false) * 2f - 1f,
                                       RcHidInput.ReadMapped(d, c.roll, true), RcHidInput.ReadMapped(d, c.pitch, true));
            }
            var k = liveCmd;
            return new Vector4(k.yaw, k.throttle * 2f - 1f, k.roll, k.pitch);
        }

        // ---- live controller view: two gimbals, switches, raw device axes ----
        RcCommand liveCmd;
        bool wantLive;

        void StickWidget()
        {
            wantLive = true;
            const float box = 250f, dot = 30f;
            float x0 = Pad, x1 = Pad + box + 40f;
            RectTransform Gimbal(float x, string caption)
            {
                var r = UiFactory.Rect("Gimbal", content, new Vector2(0, 1), new Vector2(0, 1), Vector2.zero, Vector2.zero);
                r.pivot = new Vector2(0, 1);
                r.anchoredPosition = new Vector2(x, -y - 30f);
                r.sizeDelta = new Vector2(box, box);
                var img = r.gameObject.AddComponent<Image>(); img.color = new Color(0.12f, 0.13f, 0.16f, 1f); img.material = MaterialLib.UIOverlay;
                foreach (var (amin, amax) in new[] { (new Vector2(0.495f, 0f), new Vector2(0.505f, 1f)), (new Vector2(0f, 0.495f), new Vector2(1f, 0.505f)) })
                {
                    var l = UiFactory.Rect("Axis", r, amin, amax, Vector2.zero, Vector2.zero);
                    var li = l.gameObject.AddComponent<Image>(); li.color = new Color(0.3f, 0.32f, 0.36f, 1f); li.material = MaterialLib.UIOverlay;
                }
                UiFactory.Label(content, caption, 24, TextAnchor.UpperCenter, new Color(0.7f, 0.75f, 0.8f),
                    new Vector2(0, 1), new Vector2(0, 1), new Vector2(x, -y - 28f), new Vector2(x + box, -y));
                var d = UiFactory.Rect("Dot", r, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
                d.sizeDelta = new Vector2(dot, dot);
                var di = d.gameObject.AddComponent<Image>(); di.color = UiFactory.Accent; di.material = MaterialLib.UIOverlay;
                return d;
            }
            var left = Gimbal(x0, "Linker Stick");
            var right = Gimbal(x1, "Rechter Stick");
            float half = box * 0.5f - dot * 0.5f;
            dynActs.Add(() =>
            {
                var r = RawSticks();
                Vector2 nl = new Vector2(Mathf.Clamp(r.x, -1f, 1f), Mathf.Clamp(r.y, -1f, 1f)) * half;
                Vector2 nr = new Vector2(Mathf.Clamp(r.z, -1f, 1f), Mathf.Clamp(r.w, -1f, 1f)) * half;
                if ((left.anchoredPosition - nl).sqrMagnitude > 0.25f) left.anchoredPosition = nl;
                if ((right.anchoredPosition - nr).sqrMagnitude > 0.25f) right.anchoredPosition = nr;
            });
            float tx = x1 + box + 30f;
            var t = UiFactory.Label(content, "", 24, TextAnchor.UpperLeft, Color.white,
                new Vector2(0, 1), new Vector2(1, 1), new Vector2(tx, -y - box - 30f), new Vector2(-Pad, -y));
            Func<string> f = () =>
            {
                var c = liveCmd;
                var r = RawSticks();
                var sb = new System.Text.StringBuilder();
                sb.Append("L ").Append(r.x.ToString("+0.00;-0.00")).Append(" / ").Append(r.y.ToString("+0.00;-0.00"))
                  .Append("\nR ").Append(r.z.ToString("+0.00;-0.00")).Append(" / ").Append(r.w.ToString("+0.00;-0.00"))
                  .Append("\n").Append(c.angleMode ? "[ANGLE]" : " angle")
                  .Append(game.input.CamTilt > 0 ? " [CAM+]" : game.input.CamTilt < 0 ? " [CAM-]" : "");
                return sb.ToString();
            };
            t.text = f();
            dyn.Add(new KeyValuePair<TMP_Text, Func<string>>(t, f));
            y += box + 40f;
        }

        /// <summary>Channels the radio really sends on (moved at least once, or not resting at 0): axes and buttons alike.</summary>
        static readonly HashSet<string> liveChannels = new HashSet<string>();

        static bool Sending(InputControl c, float v) => c is UnityEngine.InputSystem.Controls.ButtonControl ? v > 0.5f : Mathf.Abs(v) > 0.03f;

        void RawSignals()
        {
            var dev = game.input.Rc.FindDevice();
            if (dev == null) return;
            var all = RcHidInput.LeafAxes(dev);
            foreach (var cd in RcHidInput.Companions(dev)) all.AddRange(RcHidInput.CompanionControls(cd));   // pen / second joystick of the same transmitter
            foreach (var c in all) if (Sending(c, c.ReadValue())) liveChannels.Add(c.path);
            var shown = new List<UnityEngine.InputSystem.Controls.AxisControl>();
            foreach (var c in all) if (liveChannels.Contains(c.path)) shown.Add(c);
            Info(() => "Kanäle: " + shown.Count + "", 1, 24, UiFactory.Accent);
            // a channel that starts sending: rebuild the page so it gets its own line
            int known = shown.Count;
            dynActs.Add(() =>
            {
                foreach (var c in all)
                    if (!liveChannels.Contains(c.path) && Sending(c, c.ReadValue())) { liveChannels.Add(c.path); }
                int k = 0; foreach (var c in all) if (liveChannels.Contains(c.path)) k++;
                if (k != known) { known = k; Refresh(); }
            });
            const int cols = 2;
            const float line = 30f;
            int rowsN = Mathf.Max(1, (shown.Count + cols - 1) / cols);
            float colW = (W - 2 * Pad) / cols, h = rowsN * line + 6f;
            for (int c = 0; c < cols; c++)
            {
                int from = c * rowsN, to = Mathf.Min(shown.Count, from + rowsN);
                if (from >= to) break;
                var t = UiFactory.Label(content, "", 22, TextAnchor.UpperLeft, Color.white,
                    new Vector2(0, 1), new Vector2(0, 1), new Vector2(Pad + c * colW, -y - h), new Vector2(Pad + (c + 1) * colW - 10f, -y));
                Func<string> f = () =>
                {
                    var sb = new System.Text.StringBuilder();
                    for (int i = from; i < to; i++)
                    {
                        var ctl = shown[i];
                        float v = ctl.ReadValue();
                        bool button = ctl is UnityEngine.InputSystem.Controls.ButtonControl;
                        // buttons look like a channel too: empty bar = off, full bar = pressed
                        float bar01 = button ? (v > 0.5f ? 1f : 0f) : (v + 1f) * 0.5f;
                        int bars = Mathf.Clamp(Mathf.RoundToInt(bar01 * 10f), 0, 10);
                        string nm = (ctl.device == dev ? "" : ctl.device is UnityEngine.InputSystem.Joystick ? "2·" : ctl.device.layout.Substring(0, Mathf.Min(3, ctl.device.layout.Length)) + "·") + RcBindLearner.ControlName(ctl.name);   // neutral, not Android's "Throttle"
                        if (nm.Length > 12) nm = nm.Substring(0, 12);
                        if (i > from) sb.Append('\n');
                        sb.Append(nm.PadRight(12)).Append(' ').Append(new string('|', bars)).Append(new string('.', 10 - bars))
                          .Append(' ').Append(button ? (v > 0.5f ? "  AN " : "  AUS") : v.ToString("+0.00;-0.00"));
                    }
                    return sb.ToString();
                };
                t.text = f();
                dyn.Add(new KeyValuePair<TMP_Text, Func<string>>(t, f));
            }
            y += h + 4f;
        }

        void PageBindings()
        {
            Title("Tasten zuweisen");
            // one row per function: its name on the left; on the right every control on it (click one = remove it) and
            // "Zuweisen" to add one more. A control already on another function swaps with it.
            const float labelW = 330f, assignW = 170f, chipW = 150f, gap = 8f;
            int maxChips = Mathf.Max(1, Mathf.FloorToInt((W - 2 * Pad - labelW - assignW - gap) / (chipW + gap)));
            foreach (var it in RcBindLearner.Labels)
            {
                string id = it.id, label = it.label;
                var t = UiFactory.Label(content, "", 28, TextAnchor.MiddleLeft, Color.white,
                    new Vector2(0, 1), new Vector2(0, 1), new Vector2(Pad, -y - RowH + 8), new Vector2(Pad + labelW, -y));
                Func<string> f = () =>
                {
                    bool active = false;
                    var dev = game.input.Rc.FindDevice();
                    if (dev != null) foreach (var b in S.rc.binds) if (b.target == id && b.map != null && b.map.IsSet && RcHidInput.ReadMapped(dev, b.map, false) > 0.5f) active = true;
                    return (active ? "<color=#7CFF8A>" : "") + label + (active ? "  ●</color>" : "");
                };
                t.text = f();
                dyn.Add(new KeyValuePair<TMP_Text, Func<string>>(t, f));
                var row = new NavRow();
                var maps = S.rc.MapsFor(id);
                float x = W - Pad - assignW;
                row.b.Add(UiFactory.Button(content, "Zuweisen", new Rect(x, y, assignW, RowH - 8), () => game.input.Learner.Start(game.input.Rc, S, id, label), 26));
                int shown = Mathf.Min(maps.Count, maxChips);
                for (int i = 0; i < shown; i++)
                {
                    var m = maps[maps.Count - shown + i];   // the newest ones, right next to "Zuweisen"
                    float cx = x - gap - (shown - i) * (chipW + gap) + gap;
                    row.b.Insert(row.b.Count - 1, UiFactory.Button(content, RcBindLearner.Describe(m) + "  ×", new Rect(cx, y, chipW, RowH - 8),
                        () => { game.input.Learner.Remove(S, id, m); Refresh(); }, 24));
                }
                if (maps.Count == 0)
                {
                    UiFactory.Label(content, "frei", 24, TextAnchor.MiddleRight, new Color(0.6f, 0.65f, 0.7f),
                        new Vector2(0, 1), new Vector2(0, 1), new Vector2(Pad + labelW, -y - RowH + 8), new Vector2(x - gap - 6f, -y));
                }
                else if (maps.Count > shown)
                    UiFactory.Label(content, "+" + (maps.Count - shown), 24, TextAnchor.MiddleRight, new Color(0.6f, 0.65f, 0.7f),
                        new Vector2(0, 1), new Vector2(0, 1), new Vector2(Pad + labelW, -y - RowH + 8), new Vector2(x - gap - shown * (chipW + gap) - 6f, -y));
                rows.Add(row);
                y += RowH;
            }
            // a learning run ended (added, swapped, moved): the page is rebuilt so the chips show the new state
            bool learning = game.input.Learner.Running;
            dynActs.Add(() =>
            {
                bool now = game.input.Learner.Running;
                if (learning && !now) { learning = false; Refresh(); return; }
                learning = now;
            });
            Info(() => game.input.Learner.Message, 2, 26, UiFactory.Accent);
            Stepper("Kamera-Tempo", () => S.camTiltSpeed.ToString("0") + "°/s", () => S.camTiltSpeed = Step(S.camTiltSpeed, -5, 5, 90), () => S.camTiltSpeed = Step(S.camTiltSpeed, 5, 5, 90));
            Buttons(("Auf Standard zurücksetzen", () => { game.input.Learner.ResetAll(S, game.input.Rc.FindDevice()); Refresh(); }));
            Back(PageInput);
        }

        /// <summary>deg/s over stick deflection incl. rateMul: orange roll/pitch, blue yaw.</summary>
        void RateGraph(float h)
        {
            float w = W - 2 * Pad;
            var panel = UiFactory.Rect("RateGraph", content, new Vector2(0, 1), new Vector2(0, 1), Vector2.zero, Vector2.zero);
            panel.pivot = new Vector2(0, 1);
            panel.anchoredPosition = new Vector2(Pad, -y);
            panel.sizeDelta = new Vector2(w, h);
            var bg = panel.gameObject.AddComponent<Image>(); bg.color = new Color(0.08f, 0.09f, 0.12f, 1f); bg.material = MaterialLib.UIOverlay;
            var r = S.rates;
            float top = Mathf.Max(r.MaxRate(0), r.MaxRate(2)) * S.rateMul;
            float yMax = Mathf.Max(200f, Mathf.Ceil(top / 200f) * 200f);
            float gl = 70f, gb = 34f, gw = w - gl - 20f, gh = h - gb - 14f;   // plot area inside the panel
            Color grid = new Color(0.25f, 0.27f, 0.32f, 1f);
            for (float v = 0f; v <= yMax + 1f; v += 200f)
            {
                float py = gb + v / yMax * gh;
                Seg(panel, new Vector2(gl, py), new Vector2(gl + gw, py), 2f, grid);
                UiFactory.Label(panel, Mathf.RoundToInt(v).ToString(), 20, TextAnchor.MiddleRight, new Color(0.6f, 0.65f, 0.7f),
                    Vector2.zero, Vector2.zero, new Vector2(0, py - 12), new Vector2(gl - 8, py + 12));
            }
            for (int k = 0; k <= 4; k++)
            {
                float px = gl + k / 4f * gw;
                Seg(panel, new Vector2(px, gb), new Vector2(px, gb + gh), 2f, grid);
                UiFactory.Label(panel, (k * 25) + "%", 20, TextAnchor.MiddleCenter, new Color(0.6f, 0.65f, 0.7f),
                    Vector2.zero, Vector2.zero, new Vector2(px - 40, 4), new Vector2(px + 40, 28));
            }
            for (int ax = 0; ax < 3; ax += 2)
            {
                Color col = ax == 0 ? UiFactory.Accent : new Color(0.3f, 0.65f, 1f);
                Vector2 prev = new Vector2(gl, gb);
                for (int k = 1; k <= 40; k++)
                {
                    float st = k / 40f;
                    float v = Mathf.Abs(r.Apply(ax, st)) * S.rateMul;
                    var p = new Vector2(gl + st * gw, gb + Mathf.Min(v / yMax, 1f) * gh);
                    Seg(panel, prev, p, 5f, col);
                    prev = p;
                }
            }
            UiFactory.Label(panel, "Roll/Pitch", 22, TextAnchor.UpperLeft, UiFactory.Accent,
                new Vector2(0, 1), new Vector2(0, 1), new Vector2(gl + 12, -36), new Vector2(gl + 220, -8));
            UiFactory.Label(panel, "Yaw", 22, TextAnchor.UpperLeft, new Color(0.3f, 0.65f, 1f),
                new Vector2(0, 1), new Vector2(0, 1), new Vector2(gl + 150, -36), new Vector2(gl + 300, -8));
            UiFactory.Label(panel, "°/s nach Stick-Ausschlag", 20, TextAnchor.UpperRight, new Color(0.6f, 0.65f, 0.7f),
                new Vector2(1, 1), new Vector2(1, 1), new Vector2(-420, -34), new Vector2(-14, -8));
            y += h + 10f;
        }

        static void Seg(RectTransform panel, Vector2 a, Vector2 b, float thick, Color c)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 0.01f) return;
            var rt = UiFactory.Rect("Seg", panel, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = a;
            rt.sizeDelta = new Vector2(len + thick * 0.5f, thick);
            rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            var im = rt.gameObject.AddComponent<Image>(); im.color = c; im.material = MaterialLib.UIOverlay; im.raycastTarget = false;
        }

        void SetRatePreset(int d)
        {
            var presets = RateProfile.Presets();
            S.ratePreset = (S.ratePreset + d + presets.Length) % presets.Length;
            S.rates = presets[S.ratePreset];
            game.drone.ApplyTuning();
            Refresh();
        }

        void PageFeel()
        {
            Title("Fluggefühl");
            RateGraph(240f);
            Cycle("Flugmodus", () => S.angleMode ? "Angle" : "Acro",
                () => { S.angleMode = !S.angleMode; S.Save(); }, () => { S.angleMode = !S.angleMode; S.Save(); });
            Cycle("Rates", () => S.rates.name, () => SetRatePreset(-1), () => SetRatePreset(1));
            Stepper("Drehtempo", () => Mathf.RoundToInt(S.rateMul * 100) + "%  (" + Mathf.RoundToInt(S.rates.MaxRate(0) * S.rateMul) + "°/s)",
                () => { Tune(ref S.rateMul, -0.1f, 0.3f, 2.5f); Refresh(); }, () => { Tune(ref S.rateMul, 0.1f, 0.3f, 2.5f); Refresh(); });
            Stepper("Expo", () => S.rates.c[0].ToString("0.00"), () => SetExpo(-0.05f), () => SetExpo(0.05f));
            Stepper("Power", () => Mathf.RoundToInt(S.thrustScale * 100) + "%",
                () => Tune(ref S.thrustScale, -0.05f, 0.5f, 2f), () => Tune(ref S.thrustScale, 0.05f, 0.5f, 2f));
            Stepper("Grip in Kurven", () => Mathf.RoundToInt(S.gripScale * 100) + "%  (weniger = mehr Schwung)",
                () => Tune(ref S.gripScale, -0.1f, 0f, 2f), () => Tune(ref S.gripScale, 0.1f, 0f, 2f));
            // one motor inertia, as on the real thing: how quickly rotation and thrust follow (the stick is never delayed)
            Stepper("Motor-Trägheit", () => Mathf.RoundToInt(S.motorLagMs) + " ms" + (S.motorLagMs < 13f ? "  (leichte Props)" : S.motorLagMs > 30f ? "  (schwer)" : ""),
                () => Tune(ref S.motorLagMs, -5f, 5f, 60f), () => Tune(ref S.motorLagMs, 5f, 5f, 60f));
            Cycle("Drohne (Welten)", () => QuadPreset.ById(S.quadVr).displayName, () => { CycleQuad(ref S.quadVr, -1); game.ReloadQuad(); }, () => { CycleQuad(ref S.quadVr, 1); game.ReloadQuad(); });
            GateLastRow(new Func<bool>[] { () => !NetworkManager.LocksBuilding });   // a game runs: the host's quad for all
            Cycle("Drohne (Mixed Reality)", () => QuadPreset.ById(S.quadMr).displayName, () => { CycleQuad(ref S.quadMr, -1); game.ReloadQuad(); }, () => { CycleQuad(ref S.quadMr, 1); game.ReloadQuad(); });
            GateLastRow(new Func<bool>[] { () => !NetworkManager.LocksBuilding });
            if (NetworkManager.LocksBuilding) Info(() => "Im Mehrspieler fliegen alle die Drohne des Hosts.", 1, 22);
            Back();
        }

        void SetExpo(float d)
        {
            var r = S.rates;
            float v = Step(r.c[0], d, 0f, 1f);
            r.c[0] = r.c[1] = r.c[2] = v;
            if (!r.name.EndsWith("*")) r.name += "*";
            game.drone.ApplyTuning(); S.Save(); Refresh();
        }

        void Tune(ref float v, float d, float lo, float hi) { v = Step(v, d, lo, hi); game.drone.ApplyTuning(); }

        void SetVol(float d)
        {
            S.volume = Step(S.volume, d, 0, 1);
            var a = game.drone.GetComponent<DroneAudio>();
            if (a) a.volume = S.volume;
            if (game.race.sounds) game.race.sounds.volume = S.volume;
        }


        void CycleQuad(ref string id, int d)
        {
            int i = Array.IndexOf(QuadPreset.AllIds, id);
            i = (i + d + QuadPreset.AllIds.Length) % QuadPreset.AllIds.Length;
            id = QuadPreset.AllIds[i];
        }

        void CycleHz(int d)
        {
            int[] hz = { 72, 90, 120 };
            int i = Array.IndexOf(hz, S.refreshRate); if (i < 0) i = 1;
            S.refreshRate = hz[(i + d + hz.Length) % hz.Length];
            game.ApplyGraphics();
        }

        // ---------------------------------------------------------------- per frame

        /// <summary>Single player: the open menu pauses the game. In a multiplayer game nothing can wait for you: the
        /// game runs on, only your quad stands still where it is - it can still be shot down, the respawn timer runs,
        /// the spawn protection runs out (checked every frame: hosting or leaving happens with the menu open).</summary>
        void ApplyPause()
        {
            bool online = NetworkManager.LocksBuilding;
            Time.timeScale = IsOpen && !online ? 0f : 1f;
            DroneController.Hold = IsOpen && online;
        }

        void Update()
        {
            if (IsOpen) ApplyPause();
            string by = null;
            if (QuestButtons.MenuTap) by = "Menütaste";
            var kb = Keyboard.current;
            if (kb != null && (kb.escapeKey.wasPressedThisFrame || kb.mKey.wasPressedThisFrame)) by = "Tastatur";
            if (game.input.Rc.MenuEdge() && !game.input.Learner.Running) by = "Sender-Taste";
            if (game.input.HandMenuToggle) by = "Handgeste";
            if (HandsAndControllers.SystemOverlay) by = null;   // typing on the system keyboard: no pinch / button closes the menu
            if (by != null)
            {
                QuestLog.Mark("Menü " + (IsOpen ? "zu" : "auf") + " per " + by);
                if (IsOpen) HandsAndControllers.ShowIntro = false;   // first own close: the start labels have done their job
                ToggleOpen();
            }
            if (!IsOpen) { HideLasers(); return; }
            PollOsKeyboard();
            // while a stick wizard records, the sticks belong to it; afterwards they must come back to the centre first
            if (game.input.Learner.Running || game.input.Wizard.Running || game.input.Setup.Running) sideWait = true;
            else Navigate();

            // no Read() here: it would toggle the angle state behind the pilot's back
            if (wantLive) liveCmd = game.input.Current;
            // multiplayer page: a game started or ended - rebuild the page for it
            if ((currentPage == (Action)PageMultiplayer || currentPage == (Action)PageMain) && (NetworkManager.Instance != null && NetworkManager.Instance.Session != null) != mpShownInSession) Refresh();
            // every change rebuilds the canvas mesh: throttle live widgets to 30 Hz, texts to 10 Hz
            uiAccum += Time.unscaledDeltaTime;
            textAccum += Time.unscaledDeltaTime;
            if (uiAccum >= 1f / 30f) { uiAccum = 0f; for (int i = 0; i < dynActs.Count; i++) dynActs[i](); }
            if (textAccum >= 0.1f)
            {
                textAccum = 0f;
                RefreshTexts();
            }
            Pointer();
        }

        float uiAccum, textAccum;

        void RefreshTexts()
        {
            for (int i = 0; i < dyn.Count; i++)
            {
                var t = dyn[i].Key;
                if (t == null) continue;
                string s = dyn[i].Value();
                if (t.text != s) t.text = s;
            }
        }

        public static bool GetPointer(XRRig rig, out Ray ray, out bool clickDown, out bool hasLaser)
        {
            if (rig.XrActive)
            {
                var pose = rig.HandWorldAimPose(rig.Right);
                ray = new Ray(pose.position, pose.rotation * Vector3.forward);
                clickDown = rig.Right.TriggerDown;
                hasLaser = rig.Right.Tracked;
                return hasLaser;
            }
            var mouse = Mouse.current;
            if (mouse == null) { ray = default; clickDown = false; hasLaser = false; return false; }
            ray = rig.Cam.ScreenPointToRay(mouse.position.ReadValue());
            clickDown = mouse.leftButton.wasPressedThisFrame;
            hasLaser = false;
            return true;
        }

        void Pointer()
        {
            if (HandsAndControllers.SystemOverlay) { HideLasers(); return; }   // the system keyboard points now
            // the game is paused (no physics step): bring the button colliders to where the menu is drawn now - a menu
            // that moved (opened elsewhere, FPV rig, rebuilt page) was otherwise aimed at in its old place
            Physics.SyncTransforms();
            var rig = game.rig;
            if (rig.XrActive && (rig.Left.Tracked || rig.Right.Tracked || HandStickInput.Sub != null))
            {
                // three independent pointers: each hand's beam (its own confirm: trigger / thumb + index) and the stick
                // cursor (orange, its own OK) - none moves or clicks for another
                AimFrom(rig.Right, false, laser, hitDot);
                AimFrom(rig.Left, true, laserL, hitDotL);
                return;
            }
            laserL.gameObject.SetActive(false); hitDotL.gameObject.SetActive(false);
            if (!GetPointer(rig, out var ray, out var click, out var showLaser)) { laser.gameObject.SetActive(false); hitDot.gameObject.SetActive(false); return; }
            Cast(ray, click, showLaser, laser, hitDot);
        }

        VRButton AimFrom(XRRig.Hand h, bool left, LineRenderer l, Transform dot)
        {
            if (h.Tracked)
            {
                var pose = game.rig.HandWorldAimPose(h);
                return Cast(new Ray(pose.position, pose.rotation * Vector3.forward), h.TriggerDown, true, l, dot, left ? LeftHover : RightHover);
            }
            if (HandStickInput.TryAimRay(left, out var o, out var d))
            {
                // the beam starts 10 cm in front of the hand, not inside the ghost-hand model
                var ray = new Ray(game.rig.CameraOffset.TransformPoint(o + d.normalized * 0.10f), game.rig.CameraOffset.TransformDirection(d));
                return Cast(ray, HandGestures.MenuOk(left), true, l, dot, left ? LeftHover : RightHover);   // OS aim ray; thumb + index confirms
            }
            l.gameObject.SetActive(false); dot.gameObject.SetActive(false);
            return null;
        }

        readonly RaycastHit[] castHits = new RaycastHit[16];

        VRButton Cast(Ray ray, bool click, bool showLaser, LineRenderer l, Transform dot, Color? hoverColor = null)
        {
            float scale = game.rig.Origin.lossyScale.x;
            float len = 5f * scale;
            VRButton btn = null;
            // the beam ends on the menu (panel or button), whichever is hit first; a button under it is the target
            int nh = Physics.RaycastNonAlloc(ray, castHits, len, 1 << Layers.UI, QueryTriggerInteraction.Collide);
            float near = len, btnDist = float.MaxValue;
            for (int i = 0; i < nh; i++)
            {
                var hc = castHits[i];
                if (hc.distance < near) near = hc.distance;
                var b = hc.collider.GetComponent<VRButton>();
                if (b != null && hc.distance < btnDist) { btnDist = hc.distance; btn = b; }
            }
            len = near;
            l.gameObject.SetActive(showLaser);
            dot.gameObject.SetActive(showLaser && near < 5f * scale);
            l.widthMultiplier = 0.004f * scale;
            l.SetPosition(0, ray.origin);
            l.SetPosition(1, ray.origin + ray.direction * len);
            dot.position = ray.origin + ray.direction * len;
            dot.localScale = Vector3.one * 0.012f;
            if (btn != null)
            {
                btn.SetHover(true, hoverColor);
                if (click) { Haptics.Pulse(0.25f, 0.03f); btn.Click(); }
            }
            return btn;
        }


        // ---------------------------------------------------------------- stick / button navigation
        bool sideWait = true;

        void Navigate()
        {
            Vector2 dir = Vector2.zero;
            bool ok = false, back = false;
            var rig = game.rig;
            if (rig.XrActive)
            {
                if (rig.Left.Tracked) dir += rig.Left.Stick;
                if (rig.Right.Tracked) dir += rig.Right.Stick;
                ok |= rig.Right.PrimaryDown || rig.Left.PrimaryDown;
                back |= rig.Right.SecondaryDown || rig.Left.SecondaryDown;
            }
            // Bluetooth radio / gamepad: right stick (or D-pad / hat) moves, left stick right = OK, left = back
            float side = 0f;
            var gp = Gamepad.current;
            if (gp != null)
            {
                dir += gp.rightStick.ReadValue() + gp.dpad.ReadValue();
                side += gp.leftStick.ReadValue().x;
            }
            var d = game.input.Rc.FindDevice();
            if (d != null && !(d is Gamepad))
            {
                // radio / Android joystick: pitch-roll stick or hat moves, yaw = OK / back (no buttons: those are
                // free for the pilot's own bindings)
                var c = S.rc;
                dir.x += RcHidInput.ReadMapped(d, c.roll, true);
                dir.y += RcHidInput.ReadMapped(d, c.pitch, true);
                side += RcHidInput.ReadMapped(d, c.yaw, true);
                if (d.TryGetChildControl("axisHatX") is UnityEngine.InputSystem.Controls.AxisControl hx) dir.x += hx.ReadValue();
                if (d.TryGetChildControl("axisHatY") is UnityEngine.InputSystem.Controls.AxisControl hy) dir.y -= hy.ReadValue();   // Android: down = +
            }
            if (Mathf.Abs(side) < 0.3f) sideWait = false;
            else if (!sideWait && Mathf.Abs(side) > 0.7f)
            {
                sideWait = true;   // one action per push
                if (side > 0f) ok = true; else back = true;
            }
            var kb = Keyboard.current;
            if (kb != null)
            {
                dir += new Vector2((kb.rightArrowKey.isPressed ? 1 : 0) - (kb.leftArrowKey.isPressed ? 1 : 0),
                                   (kb.upArrowKey.isPressed ? 1 : 0) - (kb.downArrowKey.isPressed ? 1 : 0));
                ok |= kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame;
                back |= kb.backspaceKey.wasPressedThisFrame;
            }

            if (rows.Count == 0) { if (back) GoBack(); return; }
            navRow = Mathf.Clamp(navRow, 0, rows.Count - 1);
            navCol = Mathf.Max(0, Mathf.Min(navCol, rows[navRow].b.Count - 1));   // a row can be empty: never below 0

            int dx = dir.x > 0.6f ? 1 : dir.x < -0.6f ? -1 : 0;
            int dy = dir.y > 0.6f ? -1 : dir.y < -0.6f ? 1 : 0;          // stick up = row above
            if (Mathf.Abs(dir.x) > Mathf.Abs(dir.y)) dy = 0; else dx = 0;
            if (dx == 0 && dy == 0) { navHeld = false; navTimer = 0f; }
            else
            {
                bool fire;
                if (!navHeld) { fire = true; navHeld = true; navTimer = 0.4f; }
                else { navTimer -= Time.unscaledDeltaTime; fire = navTimer <= 0f; if (fire) navTimer = 0.11f; }
                if (fire) Move(dx, dy);
            }

            if (ok)
            {
                if (!navActive) { navActive = true; SnapToUsable(); Haptics.Pulse(0.15f, 0.02f); }   // the stick cursor's own OK
                else
                {
                    var row = rows[navRow];
                    if (row.b.Count > 0)
                    {
                        var b = row.stepper ? row.b[row.b.Count - 1] : row.b[Mathf.Min(navCol, row.b.Count - 1)];   // OK on a value row = "+"
                        Haptics.Pulse(0.25f, 0.03f);
                        b.Click();
                    }
                }
            }
            else if (back) GoBack();

            if (navActive && navRow < rows.Count)
            {
                if (navCol >= rows[navRow].b.Count || !Usable(rows[navRow].b[navCol])) SnapToUsable();   // it went grey (or the row is empty)
                var row = rows[navRow];
                if (row.stepper) foreach (var b in row.b) { if (b) b.SetHover(true, NavHover); }
                else if (navCol < row.b.Count && row.b[navCol]) row.b[navCol].SetHover(true, NavHover);
            }
        }

        // stick navigation skips everything greyed out: rows without a usable button, and greyed buttons in a row
        static bool Usable(VRButton b) => b != null && !b.disabled;

        bool RowUsable(int r)
        {
            foreach (var b in rows[r].b) if (Usable(b)) return true;
            return false;
        }

        /// <summary>The usable button of a row nearest to column c (-1: none).</summary>
        int NearestCol(int r, int c)
        {
            var bs = rows[r].b;
            for (int d = 0; d < bs.Count; d++)
            {
                if (c - d >= 0 && c - d < bs.Count && Usable(bs[c - d])) return c - d;
                if (c + d < bs.Count && Usable(bs[c + d])) return c + d;
            }
            return -1;
        }

        /// <summary>Onto a usable button if the current one is greyed out (or gone): this row, else the next usable row.</summary>
        void SnapToUsable()
        {
            if (rows.Count == 0) return;
            navRow = Mathf.Clamp(navRow, 0, rows.Count - 1);
            for (int k = 0; k < rows.Count; k++)
            {
                int r = (navRow + k) % rows.Count;
                int c = NearestCol(r, r == navRow ? navCol : 0);
                if (c >= 0) { navRow = r; navCol = c; return; }
            }
        }

        void Move(int dx, int dy)
        {
            Haptics.Pulse(0.12f, 0.015f);
            if (!navActive) { navActive = true; SnapToUsable(); return; }   // first touch only shows where you are
            if (dy != 0)
            {
                for (int r = navRow + dy; r >= 0 && r < rows.Count; r += dy)   // the next row with anything usable
                    if (RowUsable(r)) { navRow = r; navCol = Mathf.Max(0, NearestCol(r, navCol)); return; }
                return;   // nothing usable that way: stay
            }
            var row = rows[navRow];
            if (row.stepper) { var sb = row.b[dx < 0 ? 0 : row.b.Count - 1]; if (Usable(sb)) sb.Click(); return; }   // left / right = - / +
            for (int c = navCol + dx; c >= 0 && c < row.b.Count; c += dx)
                if (Usable(row.b[c])) { navCol = c; return; }
        }

        void GoBack()
        {
            Haptics.Pulse(0.2f, 0.03f);
            if (backAction != null) backAction();
            else { HandsAndControllers.ShowIntro = false; SetOpen(false); }   // main page: back closes the menu
        }

    }
}
