using UnityEngine;
using UnityEngine.XR.Hands;

namespace FPVSim
{
    /// <summary>Marks a body collider. The drone bounces off it; damage only when armed (see DroneController).</summary>
    public class BodyPart : MonoBehaviour { }

    /// <summary>
    /// Hands, controllers and head in the MR room, as drone hitboxes, always on in the room view.
    /// The hand's collider IS the ghost hand shape: capsules along the same bone chains, a flat box for the palm.
    /// Visible only on FpvOnly (drone camera / FPV stream), not in the headset's passthrough.
    /// Everything sits in RoomSpace (tracking-space coordinates, like the floor and the voxels): in FPV it stays in the room.
    /// </summary>
    public class BodyPresence : MonoBehaviour
    {
        FpvGame game;
        Transform root, headAnchor, controllerAnchor;
        GameObject head;
        readonly GameObject[] controllers = new GameObject[2];

        struct Bone { public XRHandJointID a, b; public GameObject go; public CapsuleCollider col; public Transform vis; }
        struct HandBody { public bool left; public Bone[] bones; public GameObject palm; public Transform palmVis; }
        HandBody[] hands;

        static readonly XRHandJointID[][] Chains = HandsAndControllers.HandChains;

        const float BoneR = 0.011f;
        static readonly Vector3 PalmSize = new Vector3(0.07f, 0.022f, 0.08f);

        public void Init(FpvGame g)
        {
            game = g;
            root = new GameObject("Body").transform;
            root.SetParent(g.rig.RoomSpace, false);   // your body stays in the room, also in FPV
            var rb = root.gameObject.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;

            hands = new HandBody[2];
            for (int h = 0; h < 2; h++)
            {
                bool left = h == 0;
                var list = new System.Collections.Generic.List<Bone>();
                foreach (var chain in Chains)
                    for (int k = 0; k + 1 < chain.Length; k++)
                        list.Add(MakeBone(left, chain[k], chain[k + 1]));

                var palm = new GameObject(left ? "Palm L" : "Palm R");
                palm.transform.SetParent(root, false);
                palm.AddComponent<BoxCollider>().size = PalmSize;
                palm.AddComponent<BodyPart>();
                hands[h] = new HandBody { left = left, bones = list.ToArray(), palm = palm, palmVis = palm.transform };
                palm.SetActive(false);
            }

            // controllers: one sphere per hand, used while that hand is not tracked by hand tracking
            controllerAnchor = new GameObject("Controllers").transform;
            controllerAnchor.SetParent(root, false);
            controllers[0] = Sphere("Ctrl L", controllerAnchor, 0.045f);
            controllers[1] = Sphere("Ctrl R", controllerAnchor, 0.045f);

            // head: a sphere at the eyes, the drone's hitbox for the head
            headAnchor = new GameObject("Head").transform;
            headAnchor.SetParent(root, false);
            head = Sphere("Head", headAnchor, 0.13f);
            var hv = Prims.Make(PrimitiveType.Sphere, head.transform, Vector3.zero, Vector3.one * 0.26f,
                                MaterialLib.AdditiveColor(new Color(0.35f, 0.7f, 1f)), false, "Head visual");
            Prims.SetLayerRecursive(hv, Layers.FpvOnly);

            root.gameObject.SetActive(false);
        }

        Bone MakeBone(bool left, XRHandJointID a, XRHandJointID b)
        {
            var go = new GameObject((left ? "L " : "R ") + a + "-" + b);
            go.transform.SetParent(root, false);
            var col = go.AddComponent<CapsuleCollider>();   // primitive capsule: along local Y
            col.radius = BoneR;
            col.height = 2f * BoneR;
            go.AddComponent<BodyPart>();
            return new Bone { a = a, b = b, go = go, col = col, vis = go.transform };   // visual: the hand model (FPV mirror)
        }

        GameObject Sphere(string name, Transform parent, float radius)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<SphereCollider>().radius = radius;
            go.AddComponent<BodyPart>();
            return go;
        }

        void Update()
        {
            if (game == null || root == null || game.view == null) return;
            bool on = game.view.IsRoom && game.rig.XrActive;
            if (root.gameObject.activeSelf != on) root.gameObject.SetActive(on);
            if (!on) return;

            var cam = game.rig.Cam.transform;
            headAnchor.localPosition = cam.localPosition;
            headAnchor.localRotation = cam.localRotation;

            foreach (var hb in hands)
            {
                bool tracked = HandStickInput.HandTracked(hb.left);
                for (int i = 0; i < hb.bones.Length; i++)
                {
                    var bone = hb.bones[i];
                    Vector3 pa = default, pb = default;
                    bool ok = tracked && HandStickInput.TryJoint(hb.left, bone.a, out pa) && HandStickInput.TryJoint(hb.left, bone.b, out pb);
                    if (bone.go.activeSelf != ok) bone.go.SetActive(ok);
                    if (!ok) continue;
                    Vector3 d = pb - pa;
                    float len = d.magnitude;
                    if (len < 1e-4f) { bone.go.SetActive(false); continue; }
                    var t = bone.go.transform;
                    t.localPosition = (pa + pb) * 0.5f;
                    t.localRotation = Quaternion.FromToRotation(Vector3.up, d / len);
                    bone.col.height = len + 2f * BoneR;
                    bone.vis.localScale = new Vector3(BoneR * 2f, (len + 2f * BoneR) * 0.5f, BoneR * 2f);
                    hb.bones[i] = bone;
                }

                Pose pp = default;
                bool palmOk = tracked && HandStickInput.TryJointPose(hb.left, XRHandJointID.Palm, out pp);
                if (hb.palm.activeSelf != palmOk) hb.palm.SetActive(palmOk);
                if (palmOk) { hb.palm.transform.localPosition = pp.position; hb.palm.transform.localRotation = pp.rotation; }
            }

            for (int i = 0; i < 2; i++)
            {
                bool left = i == 0;
                var h = left ? game.rig.Left : game.rig.Right;
                bool ok = !HandStickInput.HandTracked(left) && h.pos != null;
                var c = controllers[i];
                if (c.activeSelf != ok) c.SetActive(ok);
                if (ok) c.transform.localPosition = h.AimLocalPos;
            }
        }
    }
}
