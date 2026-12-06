using UnityEngine;
using UnityEngine.XR.ARFoundation;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

namespace FPVSim
{
    /// <summary>
    /// Mixed reality room: passthrough, a flat floor (solid slab) and the live depth room (VoxelField,
    /// fed by DepthCollision from the Quest's depth sensor). The stored OS room scan is not used: it is
    /// blocked for sideloaded apps. In FPV the room is drawn as a blueprint (floor grid + voxel mesh).
    /// </summary>
    public class MRRoom : MonoBehaviour
    {
        public XRRig rig;
        public bool Active { get; private set; }
        /// <summary>Message for the pilot (FpvGame shows it in the OSD).</summary>
        public System.Action<string> Notify;
        public bool CollisionOn = true;
        public VoxelField Voxels { get; private set; }
        /// <summary>The depth image (null until permitted, or if the device / setup does not provide it).</summary>
        public DepthFeed Feed { get; private set; }

        bool virtualLook;
        /// <summary>FPV in the room: no passthrough, the blueprint room instead.</summary>
        public bool VirtualLook
        {
            get => virtualLook;
            set { if (virtualLook == value) return; virtualLook = value; ApplyLook(); }
        }

        const string ScenePermission = "com.oculus.permission.USE_SCENE";

        ARRaycastManager arRaycast;
        bool depthStarted;
        GameObject floor;
        BoxCollider slab;
        Renderer floorOccluder, floorBlueprint;

        public void Init(XRRig r)
        {
            rig = r;
            if (rig.XrOrigin != null)
            {
                // live depth: raycasts against the sensor, no stored scene (not trust-gated)
                arRaycast = rig.XrOrigin.gameObject.AddComponent<ARRaycastManager>();
                arRaycast.enabled = false;
            }

            // floor: 50 cm slab collider (a fast quad can not slip through), passthrough occluder for the
            // headset, blueprint grid for the drone camera
            // in RoomSpace: the real room stays put in FPV, where the rig itself follows the drone
            rig.SyncRoomSpace();
            floor = new GameObject("Floor");
            floor.transform.SetParent(rig.RoomSpace, false);
            slab = floor.AddComponent<BoxCollider>();
            slab.size = new Vector3(4000f, 4f, 4000f);   // no edge: you can never fly below the floor
            slab.center = new Vector3(0f, -2f, 0f);
            floorOccluder = Prims.Make(PrimitiveType.Plane, floor.transform, new Vector3(0, -0.002f, 0), new Vector3(2, 1, 2), MaterialLib.MRSurface, false, "Occluder").GetComponent<Renderer>();
            floorOccluder.receiveShadows = true;
            floorOccluder.gameObject.layer = Layers.UI;
            floorBlueprint = Prims.Make(PrimitiveType.Plane, floor.transform, new Vector3(0, -0.002f, 0), new Vector3(400, 1, 400), MaterialLib.Blueprint, false, "Blueprint").GetComponent<Renderer>();
            floorBlueprint.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            floorBlueprint.gameObject.layer = Layers.FpvOnly;
            // light blue floor with white lines, reaching the horizon: the void below is covered when no room is scanned
            var bpm = new Material(MaterialLib.Blueprint) { name = "FloorBlueprint" };
            bpm.SetColor("_BaseColor", new Color(0.2f, 0.38f, 0.62f, 1f));
            bpm.SetColor("_LineColor", new Color(0.62f, 0.8f, 1f, 1f));
            floorBlueprint.sharedMaterial = bpm;
            floor.SetActive(false);
        }

        /// <summary>
        /// The floor slab exists only while there are no voxels: as soon as the room has voxels they are the floor
        /// (a gap in them leads into the void). No voxels (scan off, or everything reset) - the slab is back.
        /// Its blueprint look only shows while no room is scanned.
        /// </summary>
        void Update()
        {
            if (slab == null) return;
            bool hasVoxels = CollisionOn && Voxels != null && Voxels.Occupied > 0;
            if (slab.enabled == hasVoxels) slab.enabled = !hasVoxels;
            bool scanning = CollisionOn && sensorPermitted;   // the scan is available (the sensor itself pauses in FPV)
            bool voxRoom = CollisionOn && Voxels != null && Voxels.Occupied > 0;   // a loaded voxel map, even without scan permission
            if (floorBlueprint != null) floorBlueprint.enabled = !(scanning || voxRoom);
        }

        void ApplyLook()
        {
            if (floorOccluder) floorOccluder.enabled = !virtualLook;
        }

        public void SetActive(bool on)
        {
            Active = on;
            floor.SetActive(on);
            if (Voxels != null) Voxels.gameObject.SetActive(on && CollisionOn);   // not in the virtual worlds
            if (on && CollisionOn) StartDepthCollision();
            ApplyLook();
        }

        /// <summary>The live environment raycaster, once it is up (null until the sensor is ready).</summary>
        public UnityEngine.XR.OpenXR.Features.Meta.MetaOpenXRRaycastSubsystem RaycastSub =>
            arRaycast != null && arRaycast.enabled ? arRaycast.subsystem as UnityEngine.XR.OpenXR.Features.Meta.MetaOpenXRRaycastSubsystem : null;

        bool sensorPermitted;

        /// <summary>The system's depth sensing on / off (the scanner: off whenever nothing is scanned - collision off,
        /// FPV, a virtual world). Before, only our reading stopped and the sensor itself ran on for nothing.</summary>
        public void SetSensorRunning(bool on)
        {
            if (!sensorPermitted || arRaycast == null || arRaycast.enabled == on) return;
            arRaycast.enabled = on;
            QuestLog.Mark("Tiefensensor " + (on ? "an" : "aus"));
        }

        /// <summary>Turns on the depth sensor. Needs the scene permission (one OS dialog, once).</summary>
        public void StartDepthCollision()
        {
            if (depthStarted || arRaycast == null) return;
            depthStarted = true;
            Voxels = VoxelField.Create(rig.RoomSpace);
            Voxels.Import(TrackStore.LoadVoxels("room", ""));   // the working room, as it was last time
            Voxels.gameObject.SetActive(Active);
            RequestPermission(() =>
            {
                sensorPermitted = true;
                arRaycast.enabled = true;   // also checks the depth image, and the fallback
                Feed = DepthFeed.Create(transform);
                QuestLog.Mark("Tiefensensor: gestartet");
            });
        }

        void RequestPermission(System.Action then)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(ScenePermission))
            {
                var cb = new PermissionCallbacks();
                cb.PermissionGranted += _ => then();
                cb.PermissionDenied += _ => { QuestLog.Mark("USE_SCENE abgelehnt"); Notify?.Invoke("Tiefensensor nicht erlaubt"); };
                Permission.RequestUserPermission(ScenePermission, cb);
                return;
            }
#endif
            then();
        }

        /// <summary>A host's room as a virtual world: voxels and blueprint floor in every view (else only the quad's camera).</summary>
        public void ShowEverywhere(bool on)
        {
            int layer = on ? Layers.World : Layers.FpvOnly;
            floorBlueprint.gameObject.layer = layer;
            if (Voxels != null) Voxels.RenderLayer = layer;
        }

        public void SetCollision(bool on)
        {
            CollisionOn = on;
            if (on && Active) StartDepthCollision();
            if (Voxels != null) Voxels.gameObject.SetActive(on && Active);
        }

        void OnApplicationFocus(bool hasFocus)
        {
            if (hasFocus && Active) rig.SetPassthrough(!virtualLook);
        }
    }
}
