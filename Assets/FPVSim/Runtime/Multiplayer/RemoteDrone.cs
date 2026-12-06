using FPVSim.Core;
using TMPro;
using UnityEngine;

namespace FPVSim
{
    /// <summary>
    /// Another player's quad: only drawn, never simulated - the model they fly (same livery), spinning props, their
    /// name above it (always facing you), an optional team marker. Shared by race and combat.
    /// </summary>
    public class RemoteDrone : MonoBehaviour
    {
        DroneVisual vis;
        string presetId;
        TMP_Text label;
        Transform nameTag, marker;
        Color team;
        bool hasTeam;

        public static RemoteDrone Create(string name, Color? teamColor = null)
        {
            var go = new GameObject("Remote " + name);
            var rd = go.AddComponent<RemoteDrone>();
            rd.hasTeam = teamColor.HasValue;
            rd.team = teamColor ?? Color.white;
            var cv = UiFactory.CreateWorldCanvas("Name", go.transform, new Vector2(420, 70), 0.0016f, Layers.World, true);
            rd.nameTag = cv.transform;
            rd.label = UiFactory.Label(cv.transform, name, 46, TextAnchor.MiddleCenter, rd.hasTeam ? rd.team : Color.white, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            UiFactory.Outline(rd.label);
            return rd;
        }

        public void SetName(string n) { if (label && label.text != n) label.text = n; }

        /// <summary>Name and marker colour (capture the flag: the team, known a moment after joining).</summary>
        public void SetTeamColor(Color c)
        {
            if (hasTeam && team == c) return;
            hasTeam = true;
            team = c;
            if (label) label.color = c;
            if (marker != null) marker.GetComponent<Renderer>().sharedMaterial = MaterialLib.UnlitColor(c);
            else presetId = null;   // no marker yet: the model is built again with it on the next Set
        }

        /// <summary>Every other player's quad shown here (shots and rockets go off on them: only the look - whoever is hit
        /// decides the damage on his own headset).</summary>
        public static readonly System.Collections.Generic.List<RemoteDrone> All = new System.Collections.Generic.List<RemoteDrone>();
        public int PlayerId = -1;
        void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        void OnDisable() { All.Remove(this); }

        Gun gun;
        bool wantGun, charging;
        /// <summary>Combat: the gun under the frame (and its charging glow).</summary>
        public void ShowGun(bool on) { wantGun = on; if (!on && gun) { Destroy(gun.gameObject); gun = null; } }
        public void SetCharging(bool on) { charging = on; if (gun) gun.SetCharging(on); }

        bool highlighted;
        Material xray;

        /// <summary>Red outline that also shows through walls (capture the flag: this player carries the flag).
        /// The highlight is an extra material on every part, drawn after the world but before menu and OSD.</summary>
        public void SetHighlight(bool on)
        {
            if (vis == null || highlighted == on) return;
            highlighted = on;
            if (xray == null)
            {
                xray = new Material(MaterialLib.XRay);
                xray.SetFloat("_Width", 0.006f * Mathf.Max(vis.transform.lossyScale.x, 0.3f) * (presetId == "whoop65" ? 0.5f : 1f) + 0.004f);
            }
            foreach (var r in vis.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mats = new System.Collections.Generic.List<Material>(r.sharedMaterials);
                if (on && !mats.Contains(xray)) mats.Add(xray);
                if (!on) mats.Remove(xray);
                r.sharedMaterials = mats.ToArray();
            }
        }

        DroneVisual protectedVis;
        bool protectedShown;

        /// <summary>Spawn protection: see-through (the flag carrier's outline stays on top).</summary>
        public void SetProtected(bool on)
        {
            if (vis == null || (vis == protectedVis && on == protectedShown)) return;
            protectedVis = vis; protectedShown = on;
            bool hl = highlighted;
            if (hl) SetHighlight(false);
            vis.SetSeeThrough(on);
            if (hl) SetHighlight(true);
        }

        /// <summary>Pose and look; the model is rebuilt only when the quad or its look changes.</summary>
        public void Set(string preset, Vector3 pos, Quaternion rot, bool visible)
        {
            if (gameObject.activeSelf != visible) gameObject.SetActive(visible);
            if (!visible) return;
            if (preset != presetId)
            {
                presetId = preset;
                if (vis != null) Destroy(vis.gameObject);
                highlighted = false;   // a new model: the highlight is put on again by the next SetHighlight
                var p = QuadPreset.ById(preset);
                vis = DroneVisual.Build(transform, p, false);
                vis.ghostRpm = 20000f;
                audioSrc = DroneAudio.AttachRemote(gameObject, p);   // you hear where the others are
                float s = Mathf.Max(p.visualScale, 0.2f);
                nameTag.localPosition = new Vector3(0, 0.12f * s + 0.08f, 0);
                nameTag.localScale = Vector3.one * 0.0016f * Mathf.Max(s, 0.5f);
                if (hasTeam)
                {
                    if (marker != null) Destroy(marker.gameObject);
                    marker = Prims.Make(PrimitiveType.Sphere, transform, new Vector3(0, 0.06f * s, 0), Vector3.one * 0.05f * s, MaterialLib.UnlitColor(team), name: "Team").transform;
                }
            }
            if (wantGun && (gun == null || gun.PresetId != presetId))
            {
                if (gun) Destroy(gun.gameObject);
                gun = Gun.Attach(transform, QuadPreset.ById(presetId), null);
                gun.SetCharging(charging);
            }
            if (audioSrc != null && Time.deltaTime > 0f)
            {
                float kmh = (pos - transform.position).magnitude / Time.deltaTime * 3.6f / Mathf.Max(transform.lossyScale.x, 0.01f);
                audioSrc.RemoteSpeedKmh = Mathf.Lerp(audioSrc.RemoteSpeedKmh, Mathf.Min(kmh, 300f), 0.1f);
            }
            transform.SetPositionAndRotation(pos, rot);
        }

        DroneAudio audioSrc;

        void OnDestroy() { if (xray != null) Destroy(xray); }   // its own outline material goes with it

        void LateUpdate()
        {
            var cam = Camera.main;
            if (nameTag != null && cam != null) nameTag.rotation = Quaternion.LookRotation(nameTag.position - cam.transform.position, Vector3.up);
        }
    }
}
