using FPVSim.Core;
using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// Track building by hand (not in FPV, not with the menu open, not from take-off until a manual
    /// reset). Controllers: grip grabs a gate / the pad - left hand keeps gates upright (yaw only), right
    /// hand turns them freely; the pad is always yaw-only and stays floating where it is let go. Left trigger =
    /// new gate at the left hand, or delete the held one. Hands (see HandGestures): thumb + index grabs
    /// (left upright, right free), left thumb + middle = new gate at the left hand / delete the held one.
    /// </summary>
    public class TrackBuilder : MonoBehaviour
    {
        public FpvGame game;

        class Hold
        {
            public Gate gate;
            public bool pad;
            public bool free;             // right hand on a gate: follows the full hand rotation
            public Vector3 offsetPos;     // object position relative to the hand frame (yaw-only or full)
            public Quaternion offsetRot;
            public bool Active => gate != null || pad;
        }
        readonly Hold[] holds = { new Hold(), new Hold() };
        readonly Gate[] hover = new Gate[2];
        readonly bool[] padHover = new bool[2];
        readonly bool[] pinchPrev = new bool[2];

        /// <summary>True while that hand's grip press is used for grabbing (the menu must not open).</summary>
        public static readonly bool[] GripBusy = new bool[2];

        float GateSize => game.view.IsRoom ? 0.4f : 1.6f;
        float RigScale => game.rig.Origin.lossyScale.x;
        bool Allowed => game.view.View != ViewKind.Fpv && !game.menu.IsOpen && !game.BuildLocked && game.race.Track != null && !NetworkManager.LocksBuilding;

        void Update()
        {
            QuestButtons.Update(game.rig);
            // in flight: left trigger (Quest) or the assigned radio / gamepad button = gate at the quad
            if (game.BuildLocked && !game.menu.IsOpen && !NetworkManager.LocksBuilding && (game.input.GateRequested || QuestButtons.LTriggerDown)) GateAtQuad();
            if (!Allowed)
            {
                for (int i = 0; i < 2; i++)
                {
                    Release(i); SetHover(i, null, false);
                    // a pinch still held when building comes back must not grab
                    pinchPrev[i] = HandGestures.Held(i == 0, false);
                }
                return;
            }
            var rig = game.rig;
            for (int i = 0; i < 2; i++)
            {
                var h = i == 0 ? rig.Left : rig.Right;
                if (h.Tracked) ControllerHand(i, h);
                else HandTrackingHand(i);
            }
            int heldGate = holds[0].gate != null ? 0 : holds[1].gate != null ? 1 : -1;
            if (QuestButtons.LTriggerDown)
            {
                if (heldGate >= 0) DeleteHeld(heldGate);
                else if (rig.Left.Tracked) SpawnGate(HandPos(0));
            }
            else if (game.input.DeleteRequested && heldGate >= 0) DeleteHeld(heldGate);   // radio: "delete" button
            HandGestures.Holding[0] = holds[0].gate != null;
            HandGestures.Holding[1] = holds[1].gate != null;
        }

        // ------------------------------------------------------------------ controllers
        void ControllerHand(int i, XRRig.Hand h)
        {
            Vector3 p = HandPos(i);
            if (!holds[i].Active)
            {
                FindTarget(p, out var g, out bool pad);
                SetHover(i, g, pad);
                if (h.GripDown && (g != null || pad)) Grab(i, g, pad, p, HandRot(i));
                else if (h.GripDown) GripBusy[i] = false;
            }
            else
            {
                MoveHeld(i, p, HandRot(i));
                if (h.Grip < 0.35f) Release(i);
            }
        }

        Vector3 HandPos(int i)
        {
            var h = i == 0 ? game.rig.Left : game.rig.Right;
            return game.rig.CameraOffset.TransformPoint(h.LocalPos);
        }

        Quaternion HandRot(int i)
        {
            var h = i == 0 ? game.rig.Left : game.rig.Right;
            return game.rig.CameraOffset.rotation * h.LocalRot;
        }

        // ------------------------------------------------------------------ hand tracking
        /// <summary>
        /// Thumb + index of one hand (HandGestures): on a gate / the pad = grab; in empty space = a new gate,
        /// grabbed at once so it follows the hand until released. While the other hand holds a gate, this
        /// hand's pinch deletes it.
        /// </summary>
        void HandTrackingHand(int i)
        {
            bool left = i == 0;
            if (!HandStickInput.TryPinch(left, out var lp, out _)) { Release(i); SetHover(i, null, false); pinchPrev[i] = false; return; }
            bool pinch = HandGestures.GrabHeld(left);
            Vector3 p = game.rig.CameraOffset.TransformPoint(lp);
            Quaternion r = HandStickInput.TryHandRotation(left, out var hr) ? game.rig.CameraOffset.rotation * hr
                         : Quaternion.LookRotation(game.rig.FlatViewForward(), Vector3.up);
            bool down = pinch && !pinchPrev[i], up = !pinch && pinchPrev[i];
            pinchPrev[i] = pinch;

            if (holds[i].Active)
            {
                MoveHeld(i, p, r);
                if (up) Release(i);
                return;
            }
            int other = 1 - i;
            if (down && holds[other].gate != null) { DeleteHeld(other); return; }
            FindTarget(p, out var g, out bool pad);
            SetHover(i, g, pad);
            if (!down) return;
            if (g != null || pad) { Grab(i, g, pad, p, r); return; }
            SpawnGate(p);
            Grab(i, game.race.gates[game.race.gates.Count - 1], false, p, r);
        }

        // ------------------------------------------------------------------ grabbing
        void FindTarget(Vector3 p, out Gate best, out bool pad)
        {
            best = null; pad = false;
            float reach = 0.09f * RigScale;
            float bestD = reach;
            foreach (var g in game.race.gates)
            {
                if (g == null || IsHeld(g)) continue;
                float d = g.GrabDistance(p);
                if (d < bestD) { bestD = d; best = g; }
            }
            if (!holds[0].pad && !holds[1].pad)
            {
                // grab zone a little larger than the pad itself; a gate that is clearly nearer still wins
                var d = game.drone;
                float dp = Vector3.Distance(p, d.SpawnPosition);
                if (Osd.InPadGrab(d.Preset, d.SpawnPosition, d.SpawnRotation, p, reach * 0.3f) && (best == null || dp < bestD + 0.05f * RigScale)) { pad = true; best = null; }
            }
        }

        bool IsHeld(Gate g) => holds[0].gate == g || holds[1].gate == g;

        void SetHover(int i, Gate g, bool pad)
        {
            if (hover[i] != g)
            {
                if (hover[i] != null && !IsHeld(hover[i]) && hover[1 - i] != hover[i]) hover[i].SetGrabbed(false);
                hover[i] = g;
                if (g != null) { g.SetGrabbed(true); Haptics.PulseHand(i == 0, 0.15f, 0.02f); }
            }
            padHover[i] = pad;
            game.osd.SetPadHighlight(padHover[0] || padHover[1] || holds[0].pad || holds[1].pad);
        }

        static Quaternion Yaw(Quaternion q)
        {
            Vector3 f = q * Vector3.forward; f.y = 0f;
            if (f.sqrMagnitude < 1e-4f) { f = q * Vector3.up; f.y = 0f; }   // pointing straight up / down
            return f.sqrMagnitude < 1e-6f ? Quaternion.identity : Quaternion.LookRotation(f, Vector3.up);
        }

        void Grab(int i, Gate g, bool pad, Vector3 handPos, Quaternion handRot)
        {
            var hd = holds[i];
            hd.gate = g; hd.pad = pad;
            hd.free = g != null && i == 1;
            Quaternion frame = hd.free ? handRot : Yaw(handRot);
            Vector3 objPos = pad ? game.drone.SpawnPosition : g.transform.position;
            Quaternion objRot = pad ? game.drone.SpawnRotation : hd.free ? g.transform.rotation : Yaw(g.transform.rotation);
            hd.offsetPos = Quaternion.Inverse(frame) * (objPos - handPos);
            hd.offsetRot = Quaternion.Inverse(frame) * objRot;
            GripBusy[i] = true;
            if (g != null) g.SetGrabbed(true);
            Haptics.PulseHand(i == 0, 0.35f, 0.04f);
        }

        void MoveHeld(int i, Vector3 handPos, Quaternion handRot)
        {
            var hd = holds[i];
            Quaternion frame = hd.free ? handRot : Yaw(handRot);
            Vector3 pos = handPos + frame * hd.offsetPos;
            Quaternion rot = frame * hd.offsetRot;
            if (hd.gate != null) hd.gate.transform.SetPositionAndRotation(pos, rot);
            else if (hd.pad) game.drone.SetSpawn(pos, rot);   // the pad and its info board follow live
        }

        void Release(int i)
        {
            var hd = holds[i];
            if (!hd.Active) return;
            GripBusy[i] = false;
            if (hd.gate != null)
            {
                var g = hd.gate;
                hd.gate = null;
                g.SetGrabbed(false);
                game.race.GateMoved(g);
            }
            else if (hd.pad)
            {
                hd.pad = false;
                game.osd.SetPadHighlight(false);
                game.race.PadMoved(game.drone.SpawnPosition, game.drone.SpawnRotation);   // floats where you let go
                if (!game.drone.FC.Armed || game.drone.SpeedKmh < 2f) game.ResetDrone();
            }
            Haptics.PulseHand(i == 0, 0.2f, 0.03f);
        }

        void DeleteHeld(int i)
        {
            var g = holds[i].gate;
            holds[i].gate = null;
            if (g == null) return;
            if (hover[0] == g) hover[0] = null;
            if (hover[1] == g) hover[1] = null;
            game.race.RemoveGate(g);
            game.race.Flash("Tor weg (" + game.race.gates.Count + ")");
            Haptics.PulseHand(i == 0, 0.5f, 0.06f);
        }

        /// <summary>
        /// In flight (any view): a gate exactly around the quad, aligned with its camera - as if it had just flown
        /// through the middle. At an existing gate the same button deletes it. Quest: left trigger (building with the
        /// hand when not flying); radio / gamepad: the assigned button (flight group, so it may share a button with a
        /// building function). Off while the course is complete, saved or not (a race must not be ruined by accident).
        /// Every change ends the run: nothing counts until the next reset, so a course cannot be "flown" by placing gates.
        /// </summary>
        void GateAtQuad()
        {
            var race = game.race;
            var d = game.drone;
            if (race.Track == null || d == null || d.Destroyed || d.CameraMount == null) return;
            if (race.Finished) { race.Flash("Strecke fertig - Taste aus"); return; }
            Vector3 p = d.CameraMount.position;
            Gate near = null;
            float bestD = float.MaxValue;
            foreach (var g in race.gates)
            {
                if (g == null || IsHeld(g)) continue;
                float dist = Vector3.Distance(p, g.transform.position);
                if (dist < g.size * 0.75f && dist < bestD) { bestD = dist; near = g; }
            }
            string msg;
            if (near != null)
            {
                if (hover[0] == near) hover[0] = null;
                if (hover[1] == near) hover[1] = null;
                race.RemoveGate(near);
                msg = "Tor weg (" + race.gates.Count + ")";
            }
            else
            {
                race.AddGate(new GateData { position = p, rotation = d.CameraMount.rotation, size = GateSize });
                msg = "Tor " + race.gates.Count;
            }
            race.AbortRun();   // the course changed under the run
            msg += " - zählt erst nach Reset";
            race.Flash(msg);
        }

        void SpawnGate(Vector3 at)
        {
            Vector3 fwd = game.rig.FlatViewForward();   // the opening faces away from you
            var d = new GateData { position = at + fwd * GateSize * 0.6f, rotation = Quaternion.LookRotation(fwd, Vector3.up), size = GateSize };
            game.race.AddGate(d);
            game.race.Flash("Tor " + game.race.gates.Count);
            Haptics.PulseHand(true, 0.4f, 0.05f);
        }
    }
}
