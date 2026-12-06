using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.XR.OpenXR.Features.Meta;

namespace FPVSim
{
    /// <summary>
    /// Builds the VoxelField from the Quest depth sensor, live (no stored scene scan, so not blocked for sideloaded
    /// apps). Everything happens in tracking space - the space of RoomSpace, where the voxels and the room floor live.
    ///
    /// Source: the depth image itself (DepthFeed): a 96 x 96 grid of each new depth image, thousands of readings per
    /// image. Before it is trusted, its geometry is checked against the system's own depth raycast for a few images
    /// (also which way up the image lies). Should the image not be available or not match, single raycasts take
    /// over (the older, slower way).
    ///
    /// Per depth image: surfaces and free space side by side, both in an order spread over the whole image, within
    /// ~2 ms per frame; surfaces get at most 45 % of it, so clearing never starves (else removed things would stick).
    /// A newer image replaces the rest of an older one. Readings on depth edges (a big jump to a neighbour: stereo
    /// "flying pixels") are skipped.
    ///
    /// When: only in your room. Sight view: always (people walking through, things moved - solid at once), it never
    /// rests. Screen view: only until the course has been flown, and it rests half a second after the last head move
    /// (2 cm / 2°). FPV: never. Saving a track stores its voxels with it. The depth sensor is off whenever nothing is scanned.
    /// Body zone: within 0.5 m of the headset and 15 cm of a tracked hand / controller no voxel can exist (existing ones
    /// are removed each frame, readings there count as seen-through) - on top of the system removing hands from the image.
    /// </summary>
    public class DepthCollision : MonoBehaviour
    {
        public FpvGame game;
        public MRRoom room;

        const float MinDist = 0.3f;
        /// <summary>Body zone: no voxels within half a metre of the headset (your head, arms, hands close to you) ...</summary>
        const float HeadClear = 0.5f;
        /// <summary>... and around each tracked hand / controller, also with the arm stretched out.</summary>
        const float HandClear = 0.15f;
        const float BudgetMs = 2f;        // CPU time per frame for the scan
        const float SurfaceShare = 0.45f; // of it at most for surfaces: free space (removing) must never starve
        const float StillStop = 0.5f;     // s after the last head move until the scan rests
        const float EdgeJump = 0.08f;     // relative depth jump to a neighbour reading: an edge, unreliable there
        const int N = DepthFeed.G * DepthFeed.G;

        // raycast fallback
        const int MaxRaysPerFrame = 160;
        const float HalfYaw = 50f, PitchLo = -50f, PitchHi = 42f;
        const float FreeDist = 3f;        // a ray without a hit clears this far
        const float RayImagesPerSecond = 30f;

        enum Mode { Waiting, Checking, Image, Rays }
        Mode mode = Mode.Waiting;
        float waitingSince = -1f, recheckAt;
        const float RecheckEvery = 20f;

        void StartCheck(string why)
        {
            mode = Mode.Checking;
            checkImages = 0; uncheckedImages = 0;
            errUp.Clear(); errFlip.Clear();
            QuestLog.Mark("Tiefenbild: " + why + ", Prüfung läuft");
        }
        bool flipY;
        readonly List<float> errUp = new List<float>(), errFlip = new List<float>();
        int checkImages, uncheckedImages;

        DepthFeed.Frame cur;
        int hitCursor, freeCursor;
        readonly float[] z = new float[N];
        readonly bool[] edge = new bool[N];
        static readonly int[] order = MakeOrder();

        readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
        Vector3 stillPos; Quaternion stillRot = Quaternion.identity;
        float movedAt, nextRaySlot;
        uint seq;                         // raycast fallback: position in the low-discrepancy sequence
        float logAt, busyMs;
        int images, readings, logFrames;

        void Update()
        {
            if (game == null || room == null || game.view == null) return;
            // LOS: always (people walking through, things moved: at once solid to fly into);
            // screen: you watch the screen, so only while the head moves and the course is open; FPV: never
            var vk = game.view.View;
            bool los = vk == ViewKind.Los;
            bool scan = game.view.IsRoom && room.CollisionOn && !game.view.RoomVirtual && (los || (vk == ViewKind.Screen && !game.race.Finished));
            var feed = room.Feed;
            if (feed != null) feed.SetRunning(scan);
            room.SetSensorRunning(scan);   // the sensor itself too, not only our reading of it
            if (!scan) { Drop(feed); return; }
            var field = room.Voxels;
            if (field == null) return;

            var head = game.rig.Cam.transform;   // tracking space, not world: in FPV the rig follows the quad
            Vector3 hp = head.localPosition;
            Quaternion hr = head.localRotation;
            float now = Time.unscaledTime;
            if ((hp - stillPos).sqrMagnitude > 0.02f * 0.02f || Quaternion.Angle(hr, stillRot) > 2f) { movedAt = now; stillPos = hp; stillRot = hr; }
            bool resting = !los && now - movedAt > StillStop;   // LOS never rests

            UpdateBody(hp);
            field.EraseSphere(hp, HeadClear);
            for (int h = 0; h < handCount; h++) field.EraseSphere(hands[h], HandClear);

            watch.Restart();
            var sub = room.RaycastSub;
            if (mode == Mode.Waiting)
            {
                // the wait only counts once the image feed exists (it starts after the permission dialog):
                // before, the 6 s ran out during the dialog and the scan stayed on single rays for the whole session
                if (feed == null) waitingSince = -1f;
                else if (waitingSince < 0f) waitingSince = now;
                if (feed != null && feed.Frames > 0) StartCheck("erste Bilder");
                else if (waitingSince >= 0f && now - waitingSince > 6f) { mode = Mode.Rays; recheckAt = now + RecheckEvery; QuestLog.Mark("Tiefenbild: keine Bilder - Einzelstrahlen"); }
                else if (!resting && sub != null) Rays(sub, field, hp, hr, now);   // meanwhile the single rays scan already
            }
            // single rays scan ~50x less than the image: whenever images come, try the image again now and then
            else if (mode == Mode.Rays && feed != null && feed.Frames > 0 && now >= recheckAt) StartCheck("neuer Versuch");
            if (mode == Mode.Checking) Check(feed, sub);
            else if (mode == Mode.Image) { if (resting) Drop(feed); else Scan(feed, field, hp); }
            else if (mode == Mode.Rays && !resting && sub != null) Rays(sub, field, hp, hr, now);
            busyMs += (float)watch.Elapsed.TotalMilliseconds;
            logFrames++;

            if (now > logAt)
            {
                logAt = now + 2f;
                QuestLog.Mark("Tiefen-Scan " + mode + (flipY ? " (gedreht)" : "") + ": " + images / 2 + " Bilder/s, " + readings / 2 + " Messungen/s, "
                    + (busyMs / Mathf.Max(1, logFrames)).ToString("0.00") + " ms/Frame, " + field.Occupied + " Voxel" + (resting ? ", ruht" : ""));
                images = readings = logFrames = 0; busyMs = 0f;
            }
        }

        void Drop(DepthFeed feed)
        {
            if (feed == null) return;
            feed.Release(cur); cur = null;
            feed.Release(feed.Take());
        }

        // ---- depth image -------------------------------------------------------------------------------------

        void Scan(DepthFeed feed, VoxelField field, Vector3 hp)
        {
            var newer = feed.Take();
            if (newer != null) { feed.Release(cur); cur = newer; Begin(field); }
            if (cur == null) return;
            // surfaces and free space side by side, both spread over the image: surfaces get at most part of the
            // budget, so moved or removed things clear as reliably as new ones appear
            while (hitCursor < N && watch.Elapsed.TotalMilliseconds < BudgetMs * (freeCursor < N ? SurfaceShare : 1f))
            {
                int i = order[hitCursor++];
                if (edge[i] || !Reading(i, out var o, out var dir, out var dist)) continue;
                Vector3 p = o + dir * dist;
                if (dist < MinDist || InBody(hp, p)) continue;
                // the measured point lies ON the surface: half a voxel into it, so the voxel's face sits at the
                // surface (on the floor: the top face at floor level, not a whole voxel above it)
                field.Surface(p + Inward(i, dir) * (VoxelField.V * 0.5f), dist);
                readings++;
            }
            while (freeCursor < N && watch.Elapsed.TotalMilliseconds < BudgetMs)
            {
                int i = order[freeCursor++];
                if (edge[i] || !Reading(i, out var o, out var dir, out var dist)) continue;
                field.Free(o, dir, dist, MinDist);
            }
            if (freeCursor >= N && hitCursor >= N) { feed.Release(cur); cur = null; }
        }

        /// <summary>A new depth image: linear depth per reading and its edges.</summary>
        void Begin(VoxelField field)
        {
            field.Slot++;
            images++;
            hitCursor = freeCursor = 0;
            var zp = cur.zParams;
            for (int i = 0; i < N; i++)
            {
                float r = cur.raw[i];
                z[i] = r > 0f && r < 1f ? zp.x / (r * 2f - 1f + zp.y) : -1f;   // Meta's NDC -> linear depth
            }
            const int G = DepthFeed.G;
            for (int y = 0; y < G; y++)
                for (int x = 0; x < G; x++)
                {
                    int i = y * G + x;
                    float d = z[i];
                    bool e = d <= 0f;
                    if (!e)
                    {
                        float lim = d * EdgeJump;
                        if (x > 0 && Jump(d, z[i - 1], lim)) e = true;
                        else if (x < G - 1 && Jump(d, z[i + 1], lim)) e = true;
                        else if (y > 0 && Jump(d, z[i - G], lim)) e = true;
                        else if (y < G - 1 && Jump(d, z[i + G], lim)) e = true;
                    }
                    edge[i] = e;
                }
        }

        static bool Jump(float d, float n, float lim) => n > 0f && Mathf.Abs(d - n) > lim;

        /// <summary>
        /// Direction into the surface at reading i: the surface normal from the neighbouring readings (pointing away
        /// from the sensor); along the ray where the neighbours are missing.
        /// </summary>
        Vector3 Inward(int i, Vector3 dir)
        {
            const int G = DepthFeed.G;
            int x = i % G, y = i / G;
            if (x < 1 || y < 1 || x > G - 2 || y > G - 2) return dir;
            if (!Point(i - 1, out var l) || !Point(i + 1, out var r) || !Point(i - G, out var d) || !Point(i + G, out var u)) return dir;
            Vector3 n = Vector3.Cross(r - l, u - d);
            if (n.sqrMagnitude < 1e-10f) return dir;
            n.Normalize();
            return Vector3.Dot(n, dir) < 0f ? -n : n;
        }

        /// <summary>The surface point of reading i (no edge, valid depth).</summary>
        bool Point(int i, out Vector3 p)
        {
            p = default;
            if (edge[i]) return false;
            float r = cur.raw[i];
            if (!(r > 0f && r < 1f)) return false;
            const int G = DepthFeed.G;
            float nx = ((i % G) + 0.5f) / G * 2f - 1f;
            float ny = ((i / G) + 0.5f) / G * 2f - 1f;
            if (flipY) ny = -ny;
            p = Unproject(cur.invPV, nx, ny, r * 2f - 1f);
            return true;
        }

        /// <summary>Reading i of the current image as a ray in tracking space: from the depth camera's near plane to the surface.</summary>
        bool Reading(int i, out Vector3 origin, out Vector3 dir, out float dist) => Reading(cur, i, flipY, out origin, out dir, out dist);

        static bool Reading(DepthFeed.Frame f, int i, bool flip, out Vector3 origin, out Vector3 dir, out float dist)
        {
            origin = dir = default; dist = 0f;
            float r = f.raw[i];
            if (!(r > 0f && r < 1f)) return false;              // no depth there (or infinitely far)
            const int G = DepthFeed.G;
            float nx = ((i % G) + 0.5f) / G * 2f - 1f;
            float ny = ((i / G) + 0.5f) / G * 2f - 1f;
            if (flip) ny = -ny;
            var m = f.invPV;
            origin = Unproject(m, nx, ny, -1f);
            Vector3 p = Unproject(m, nx, ny, r * 2f - 1f);
            Vector3 d = p - origin;
            dist = d.magnitude;
            if (!(dist > 1e-4f) || float.IsInfinity(dist)) return false;
            dir = d / dist;
            return true;
        }

        static Vector3 Unproject(in Matrix4x4 m, float x, float y, float zNdc)
        {
            float w = m.m30 * x + m.m31 * y + m.m32 * zNdc + m.m33;
            return new Vector3(m.m00 * x + m.m01 * y + m.m02 * zNdc + m.m03,
                               m.m10 * x + m.m11 * y + m.m12 * zNdc + m.m13,
                               m.m20 * x + m.m21 * y + m.m22 * zNdc + m.m23) / w;
        }

        /// <summary>Spreads the readings over the image: any part of the order covers the whole view evenly.</summary>
        static int[] MakeOrder()
        {
            var o = new int[N];
            const long Step = 5695;   // ~ golden ratio of N, coprime to N = 9216
            for (int k = 0; k < N; k++) o[k] = (int)(k * Step % N);
            return o;
        }

        // ---- check against the system raycast ---------------------------------------------------------------

        /// <summary>
        /// The image's geometry must agree with the system's own depth raycast (same sensor, other path): a few
        /// readings per image, both ways up. The better one wins if it is within 12 cm (median), else raycasts take over.
        /// </summary>
        void Check(DepthFeed feed, MetaOpenXRRaycastSubsystem sub)
        {
            if (feed == null) { mode = Mode.Rays; return; }
            var f = feed.Take();
            if (f == null) return;
            if (sub != null)
            {
                checkImages++;
                for (int k = 0; k < 12; k++)
                {
                    int i = order[(checkImages * 12 + k) * 97 % N];
                    Probe(f, i, false, sub, errUp);
                    Probe(f, i, true, sub, errFlip);
                }
            }
            else if (++uncheckedImages >= 90)
            {
                // no system raycast to check against (it never came up): the image is all there is - use it
                feed.Release(f);
                flipY = false; mode = Mode.Image;
                QuestLog.Mark("Tiefenbild-Prüfung: kein System-Raycast -> Tiefenbild ungeprüft");
                return;
            }
            feed.Release(f);
            // enough samples for a verdict (a few images can bring too few valid probes: then look at more images)
            bool enough = errUp.Count >= 40 && errFlip.Count >= 40;
            if (checkImages < 15 || (!enough && checkImages < 90)) return;
            float up = Median(errUp), flip = Median(errFlip);
            flipY = flip < up;
            float best = Mathf.Min(up, flip);
            mode = best < 0.12f ? Mode.Image : Mode.Rays;
            if (mode == Mode.Rays) recheckAt = Time.unscaledTime + RecheckEvery;
            QuestLog.Mark("Tiefenbild-Prüfung: Abweichung " + up.ToString("0.000") + " m / gedreht " + flip.ToString("0.000") + " m ("
                + errUp.Count + "/" + errFlip.Count + " Proben) -> " + (mode == Mode.Image ? "Tiefenbild" : "Einzelstrahlen"));
        }

        static void Probe(DepthFeed.Frame f, int i, bool flip, MetaOpenXRRaycastSubsystem sub, List<float> errs)
        {
            if (!Reading(f, i, flip, out var o, out var dir, out var dist) || dist < 0.5f || dist > 4f) return;
            var r = sub.RaycastEnvironment(new Ray(o, dir), VoxelField.MaxRange);
            if (r.status.IsError() || !r.value.IsHit()) return;
            errs.Add(Mathf.Abs(r.value.hit.distance - dist));
        }

        static float Median(List<float> v)
        {
            if (v.Count < 20) return float.MaxValue;
            v.Sort();
            return v[v.Count / 2];
        }

        // ---- raycast fallback -------------------------------------------------------------------------------

        void Rays(MetaOpenXRRaycastSubsystem sub, VoxelField field, Vector3 hp, Quaternion hr, float now)
        {
            if (now >= nextRaySlot) { field.Slot++; images++; nextRaySlot = now + 1f / RayImagesPerSecond; }   // the image rate is unknown here: assumed
            for (int n = 0; n < MaxRaysPerFrame; n++)
            {
                if (n > 8 && watch.Elapsed.TotalMilliseconds > BudgetMs) break;
                seq++;
                float yaw = Mathf.Lerp(-HalfYaw, HalfYaw, Halton(seq, 2)), pitch = Mathf.Lerp(PitchLo, PitchHi, Halton(seq, 3));
                Vector3 dir = (hr * (Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward)).normalized;
                var r = sub.RaycastEnvironment(new Ray(hp, dir), VoxelField.MaxRange);
                if (r.status.IsError()) continue;
                var v = r.value;
                if (v.IsHit())
                {
                    float dist = v.hit.distance;
                    if (dist < MinDist) continue;                                       // hand in front of the lens: keep what we know
                    field.Integrate(hp, dir, dist, !InBody(hp, hp + dir * dist), MinDist);   // your body: seen through, no voxel
                    readings++;
                }
                else if (v.hitStatus == EnvironmentRaycastHitStatus.NoHit)
                    field.Integrate(hp, dir, FreeDist, false, MinDist);
                // occluded / outside the view / invalid: nothing seen, nothing changed
            }
        }

        static float Halton(uint i, uint b)
        {
            float f = 1f, r = 0f;
            while (i > 0) { f /= b; r += f * (i % b); i /= b; }
            return r;
        }

        // ---- body zone --------------------------------------------------------------------------------------

        readonly Vector3[] hands = new Vector3[4];
        int handCount;

        void UpdateBody(Vector3 hp)
        {
            int nh = 0;
            if (HandStickInput.TryJoint(true, XRHandJointID.Palm, out var pl)) hands[nh++] = pl;   // each hand on its own
            if (HandStickInput.TryJoint(false, XRHandJointID.Palm, out var pr)) hands[nh++] = pr;
            if (game.rig.Left.Tracked) hands[nh++] = game.rig.Left.LocalPos;
            if (game.rig.Right.Tracked) hands[nh++] = game.rig.Right.LocalPos;
            handCount = nh;
        }

        bool InBody(Vector3 head, Vector3 p)
        {
            if ((p - head).sqrMagnitude < HeadClear * HeadClear) return true;
            for (int h = 0; h < handCount; h++) if ((p - hands[h]).sqrMagnitude < HandClear * HandClear) return true;
            return false;
        }
    }
}
