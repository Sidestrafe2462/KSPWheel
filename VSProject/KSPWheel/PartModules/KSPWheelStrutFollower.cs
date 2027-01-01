using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace KSPWheel
{
    // Adapted from LoftMotionModule.Flight, FollowEditorChildren and
    // AttachmentMotion/FlightAttachmentPose in KerbalLoftworks-dev.
    // Owns attachment poses, never reparents Part transforms or teleports rigidbodies.
    internal sealed class KSPWheelStrutFollower
    {
        private readonly Part owner;
        private readonly Transform mount;
        private bool poseKnown;
        private readonly Dictionary<Part, Pose> last = new Dictionary<Part, Pose>();
        private readonly Dictionary<Part, Pose> rest = new Dictionary<Part, Pose>();
        private readonly Dictionary<uint, Pose> saved = new Dictionary<uint, Pose>();
        private readonly List<Part> children = new List<Part>();
        private readonly List<Part> staleChildren = new List<Part>();
        private readonly Dictionary<ConfigurableJoint, Binding> bindings = new Dictionary<ConfigurableJoint, Binding>();
        private readonly List<ConfigurableJoint> staleJoints = new List<ConfigurableJoint>();
        private readonly Dictionary<Part, Discovery> discoveries = new Dictionary<Part, Discovery>();
        private static readonly FieldInfo JointList = typeof(PartJoint).GetField("joints", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        private struct Pose { public Vector3 Position; public Quaternion Rotation; }
        private sealed class Discovery
        {
            public PartJoint Attachment;
            public float Retry;
            public readonly List<ConfigurableJoint> Joints = new List<ConfigurableJoint>();
        }

        private sealed class Binding
        {
            public Part Child;
            public PartJoint Attachment;
            public ConfigurableJoint Joint;
            public bool Connected;
            public Vector3 Anchor, ConnectedAnchor;
            public Vector3 ChildAnchor;
            public Quaternion ChildBodyRotation;
            public Quaternion Relative, Basis, Target;
            public ConfigurableJointMotion X, Y, Z, AX, AY, AZ;
            public JointDrive Drive;
            public RotationDriveMode Mode;
            public bool AutoAnchor;

            public void Restore()
            {
                if (Joint == null) return;
                Joint.autoConfigureConnectedAnchor = false;
                Joint.anchor = Anchor; Joint.connectedAnchor = ConnectedAnchor;
                Joint.xMotion = X; Joint.yMotion = Y; Joint.zMotion = Z;
                Joint.angularXMotion = AX; Joint.angularYMotion = AY; Joint.angularZMotion = AZ;
                Joint.targetRotation = Target; Joint.rotationDriveMode = Mode; Joint.slerpDrive = Drive;
                Joint.autoConfigureConnectedAnchor = AutoAnchor;
            }
        }

        public KSPWheelStrutFollower(Part part, Transform target, ConfigNode state)
        {
            owner = part; mount = target;
            if (state == null) return;
            foreach (var node in state.GetNodes("CHILD"))
            {
                uint id;
                if (!uint.TryParse(node.GetValue("craftID"), out id) || id == 0 ||
                    !node.HasValue("position") || !node.HasValue("rotation")) continue;
                saved[id] = new Pose { Position = ConfigNode.ParseVector3(node.GetValue("position")),
                    Rotation = ConfigNode.ParseQuaternion(node.GetValue("rotation")) };
            }
        }

        private Pose Capture(Part child, Pose frame)
        {
            return new Pose {
                Position = Quaternion.Inverse(frame.Rotation) * (owner.transform.InverseTransformPoint(child.transform.position) - frame.Position),
                Rotation = Quaternion.Inverse(frame.Rotation) * Quaternion.Inverse(owner.transform.rotation) * child.transform.rotation };
        }

        private Pose Rest(Part child, Pose frame)
        {
            Pose value;
            if (!rest.TryGetValue(child, out value))
            {
                if (child.parent != owner || child.craftID == 0 ||
                    !saved.TryGetValue(child.craftID, out value)) value = Capture(child, frame);
                rest[child] = value;
            }
            return value;
        }

        public void Save(ConfigNode node)
        {
            if (owner == null || mount == null) return;
            var frame = MountPose();
            if (HighLogic.LoadedSceneIsEditor) RestoreEditorChildren(frame);
            var state = node.AddNode("STRUT_FOLLOW_POSES");
            foreach (var child in owner.children)
            {
                if (child == null || child.craftID == 0) continue;
                var value = HighLogic.LoadedSceneIsEditor ? Capture(child, frame) : Rest(child, frame);
                var entry = state.AddNode("CHILD");
                entry.AddValue("craftID", child.craftID);
                entry.AddValue("position", ConfigNode.WriteVector(value.Position));
                entry.AddValue("rotation", ConfigNode.WriteQuaternion(value.Rotation));
            }
        }

        private Pose MountPose()
        {
            return new Pose { Position = owner.transform.InverseTransformPoint(mount.position),
                Rotation = Quaternion.Inverse(owner.transform.rotation) * mount.rotation };
        }

        private void RestoreEditorChildren(Pose frame)
        {
            foreach (var child in owner.children)
            {
                Pose offset;
                if (child == null || rest.ContainsKey(child) || child.craftID == 0 ||
                    !saved.TryGetValue(child.craftID, out offset)) continue;
                var targetPosition = owner.transform.TransformPoint(frame.Position + frame.Rotation * offset.Position);
                var targetRotation = owner.transform.rotation * frame.Rotation * offset.Rotation;
                var beforePosition = child.transform.position;
                var beforeRotation = child.transform.rotation;
                var delta = targetRotation * Quaternion.Inverse(beforeRotation);
                var branch = new List<Part> { child };
                Collect(child, branch, false);
                var poses = new Pose[branch.Count];
                for (int i = 0; i < branch.Count; ++i)
                    poses[i] = new Pose { Position = targetPosition + delta * (branch[i].transform.position - beforePosition),
                        Rotation = delta * branch[i].transform.rotation };
                for (int i = 0; i < branch.Count; ++i)
                {
                    branch[i].transform.position = poses[i].Position;
                    branch[i].transform.rotation = poses[i].Rotation;
                }
                if (EditorLogic.RootPart != null)
                    foreach (var item in branch) item.UpdateOrgPosAndRot(EditorLogic.RootPart);
                rest[child] = offset;
                last[child] = new Pose { Position = frame.Position + frame.Rotation * offset.Position,
                    Rotation = frame.Rotation * offset.Rotation };
            }
        }

        private static void Collect(Part parent, List<Part> result, bool physicslessOnly)
        {
            foreach (var child in parent.children)
            {
                if (child == null) continue;
                if (physicslessOnly && child.Rigidbody != null && child.Rigidbody != parent.Rigidbody) continue;
                result.Add(child);
                Collect(child, result, physicslessOnly);
            }
        }

        private void DisableChildAutostruts()
        {
            foreach (var child in owner.children)
            {
                if (child == null || child.parent != owner || child.autoStrutMode == Part.AutoStrutMode.Off) continue;
                child.autoStrutMode = Part.AutoStrutMode.Off;
                child.ReleaseAutoStruts();
                child.UpdateAutoStrut();
            }
        }

        // Sample after ALG and model constraints have posed the strut.
        public void LateUpdate()
        {
            if (owner == null || mount == null) return;
            DisableChildAutostruts();
            var next = MountPose();
            poseKnown = true;
            if (HighLogic.LoadedSceneIsEditor)
            {
                RestoreEditorChildren(next);
                children.Clear(); Collect(owner, children, false);
                MoveTransforms(next);
            }
            else if (HighLogic.LoadedSceneIsFlight && !owner.packed)
            {
                // Lights must match the rendered strut as well as the physics
                // pose. Absolute offsets make this safe between physics steps.
                children.Clear(); Collect(owner, children, true);
                MoveTransforms(next);
            }
        }

        private void MoveTransforms(Pose next)
        {
            // Snapshot all world poses before assigning any ancestor transforms.
            var poses = new Pose[children.Count];
            for (int i = 0; i < children.Count; ++i)
            {
                var child = children[i];
                var current = new Pose { Position = owner.transform.InverseTransformPoint(child.transform.position),
                    Rotation = Quaternion.Inverse(owner.transform.rotation) * child.transform.rotation };
                Pose previous;
                // Only movement after initialization establishes a new offset.
                // Reload must restore the saved offset before tracking edits.
                if (HighLogic.LoadedSceneIsEditor && last.TryGetValue(child, out previous) && (
                    (current.Position - previous.Position).sqrMagnitude > 1e-8f ||
                    Quaternion.Angle(current.Rotation, previous.Rotation) > .001f)) rest[child] = Capture(child, next);
                var offset = Rest(child, next);
                var local = new Pose { Position = next.Position + next.Rotation * offset.Position,
                    Rotation = next.Rotation * offset.Rotation };
                last[child] = local;
                poses[i] = new Pose { Position = owner.transform.TransformPoint(local.Position), Rotation = owner.transform.rotation * local.Rotation };
            }
            for (int i = 0; i < children.Count; ++i)
            {
                children[i].transform.position = poses[i].Position; children[i].transform.rotation = poses[i].Rotation;
                if (HighLogic.LoadedSceneIsEditor && EditorLogic.RootPart != null) children[i].UpdateOrgPosAndRot(EditorLogic.RootPart);
            }
            staleChildren.Clear();
            foreach (var pair in last) if (pair.Key == null || !children.Contains(pair.Key)) staleChildren.Add(pair.Key);
            foreach (var child in staleChildren) last.Remove(child);
        }

        public void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || owner == null || mount == null) return;
            DisableChildAutostruts();
            if (!poseKnown) return;
            if (owner.packed) { Restore(); return; }
            var next = MountPose();
            // Physicsless lights have no independent joint: move their transforms
            // in the physics step. Physical descendants remain solver controlled.
            children.Clear(); Collect(owner, children, true); MoveTransforms(next);
            staleJoints.Clear();
            foreach (var pair in bindings)
                if (pair.Key == null || pair.Key.connectedBody == null || pair.Value.Child == null ||
                    pair.Value.Child.parent != owner || pair.Value.Child.attachJoint != pair.Value.Attachment) staleJoints.Add(pair.Key);
            foreach (var joint in staleJoints) { bindings[joint].Restore(); bindings.Remove(joint); }
            staleChildren.Clear();
            foreach (var pair in discoveries)
                if (pair.Key == null || pair.Key.parent != owner || pair.Key.attachJoint != pair.Value.Attachment) staleChildren.Add(pair.Key);
            foreach (var child in staleChildren) discoveries.Remove(child);
            foreach (var child in owner.children)
            {
                if (child == null || child.packed || child.attachJoint == null || owner.Rigidbody == null ||
                    child.Rigidbody == null || child.Rigidbody == owner.Rigidbody) continue;
                var attachment = child.attachJoint;
                if (attachment.Parent != owner || attachment.Child != child) continue;
                Discovery discovery;
                if (!discoveries.TryGetValue(child, out discovery))
                { discovery = new Discovery { Attachment = attachment }; discoveries.Add(child, discovery); }
                discovery.Joints.RemoveAll(joint => joint == null || joint.connectedBody == null);
                if (discovery.Joints.Count == 0 && Time.time >= discovery.Retry)
                {
                    discovery.Retry = Time.time + 1f;
                    var values = JointList == null ? null : JointList.GetValue(attachment) as IEnumerable;
                    if (values != null) foreach (var value in values)
                    { var joint = value as ConfigurableJoint; if (joint != null) discovery.Joints.Add(joint); }
                }
                foreach (var joint in discovery.Joints)
                {
                    if (joint == null || joint.connectedBody == null || joint.configuredInWorldSpace || joint.swapBodies) continue;
                    bool connected = attachment.Target == owner && attachment.Host == child;
                    if (!connected && !(attachment.Host == owner && attachment.Target == child)) continue;
                    Binding binding;
                    if (!bindings.TryGetValue(joint, out binding))
                    {
                        binding = Bind(child, attachment, joint, connected);
                        bindings.Add(joint, binding);
                    }
                    var offset = Rest(child, next);
                    var desiredPosition = owner.transform.TransformPoint(next.Position + next.Rotation * offset.Position);
                    var desiredRotation = owner.transform.rotation * next.Rotation * offset.Rotation;
                    var point = desiredPosition + desiredRotation * binding.ChildAnchor;
                    if (binding.Connected) joint.connectedAnchor = joint.connectedBody.transform.InverseTransformPoint(point);
                    else joint.anchor = joint.transform.InverseTransformPoint(point);
                    var desiredBodyRotation = desiredRotation * binding.ChildBodyRotation;
                    var desired = binding.Connected
                        ? Quaternion.Inverse(joint.connectedBody.rotation) * desiredBodyRotation
                        : Quaternion.Inverse(desiredBodyRotation) * joint.transform.rotation;
                    joint.targetRotation = Quaternion.Inverse(binding.Basis) * Quaternion.Inverse(desired) * binding.Relative * binding.Basis * binding.Target;
                }
            }
        }

        private Binding Bind(Part child, PartJoint attachment, ConfigurableJoint joint, bool connected)
        {
            var z = Vector3.Cross(joint.axis, joint.secondaryAxis).normalized;
            var binding = new Binding { Child = child, Attachment = attachment, Joint = joint, Connected = connected,
                Anchor = joint.anchor, ConnectedAnchor = joint.connectedAnchor, AutoAnchor = joint.autoConfigureConnectedAnchor,
                Relative = Quaternion.Inverse(joint.connectedBody.rotation) * joint.transform.rotation,
                Basis = Quaternion.LookRotation(z, Vector3.Cross(z, joint.axis).normalized), Target = joint.targetRotation,
                X = joint.xMotion, Y = joint.yMotion, Z = joint.zMotion,
                AX = joint.angularXMotion, AY = joint.angularYMotion, AZ = joint.angularZMotion,
                Mode = joint.rotationDriveMode, Drive = joint.slerpDrive };
            var childAnchor = connected ? joint.transform.TransformPoint(joint.anchor) : joint.connectedBody.transform.TransformPoint(joint.connectedAnchor);
            binding.ChildAnchor = Quaternion.Inverse(child.transform.rotation) * (childAnchor - child.transform.position);
            binding.ChildBodyRotation = Quaternion.Inverse(child.transform.rotation) * (connected ? joint.transform.rotation : joint.connectedBody.rotation);
            joint.autoConfigureConnectedAnchor = false;
            joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Locked;
            // ALG can combine fold, off-axis and user strut angle: unlike a
            // single Loftworks hinge this needs a full orientation drive.
            joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = ConfigurableJointMotion.Free;
            joint.rotationDriveMode = RotationDriveMode.Slerp;
            var inertia = child.Rigidbody.inertiaTensor;
            float mass = Mathf.Clamp(child.Rigidbody.mass, .01f, 10000f);
            float radius = Mathf.Clamp(owner.transform.InverseTransformPoint(childAnchor).magnitude, .1f, 100f);
            float moment = Mathf.Clamp(Mathf.Max(Mathf.Max(inertia.x, Mathf.Max(inertia.y, inertia.z)), mass * radius * radius * .25f), .001f, 1000000f);
            float spring = Mathf.Clamp(moment * 1600f, 1f, 10000000f);
            joint.slerpDrive = new JointDrive { positionSpring = spring,
                positionDamper = Mathf.Clamp(2f * Mathf.Sqrt(spring * moment), .01f, 1000000f),
                maximumForce = Mathf.Clamp(Mathf.Max(moment * 120f, mass * 120f * radius), 500f, 2500000f) };
            return binding;
        }

        public void Restore()
        {
            foreach (var binding in bindings.Values) binding.Restore();
            bindings.Clear(); discoveries.Clear(); last.Clear(); poseKnown = false;
        }
    }
}
