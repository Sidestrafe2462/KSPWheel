using System;
using System.Collections.Generic;
using UnityEngine;
using KSPWheel.PartModules;

namespace KSPWheel
{
    /// <summary>
    /// Changes the length of a track by changing the spacing of its wheels, without changing the size of the wheels.<para/>
    /// Wheel colliders, track bones, suspension, wheel meshes, and struts are moved along the length of the track.
    /// The remaining static meshes and their colliders (e.g. the side frame) are stretched to match.<para/>
    /// All positions are calculated from the part prefab, so it can be applied repeatedly, and to cloned parts, without accumulating offsets.
    /// </summary>
    public class KSPWheelTrackLength
    {

        private class MovedTransform
        {
            public Transform transform;
            public KSPWheelSuspension suspension;//if not null, this module resets the position of the transform every frame
            public Vector3 axis;//length axis, in the local space of the parent transform
            public float position;//default position along the axis
            public float offset;//default distance from the center of the track along the axis

            public void apply(float length)
            {
                float target = position + offset * (length - 1f);
                transform.localPosition = setPosition(transform.localPosition, target);
                if (suspension != null) { suspension.defaultPos = setPosition(suspension.defaultPos, target); }
            }

            //only changes the position along the length axis, so that suspension/etc is not affected
            private Vector3 setPosition(Vector3 current, float target)
            {
                return current + axis * (target - Vector3.Dot(current, axis));
            }
        }

        private class StretchedMesh
        {
            public MeshFilter filter;//only one of filter or collider will be populated
            public MeshCollider collider;
            public Mesh source;
            public Mesh generated;
            public Vector3 axis;//length axis, in the local space of the mesh
            public float center;//center of the track along the axis

            public void apply(float length)
            {
                Mesh previous = generated;
                generated = length == 1f ? null : createMesh(length);
                Mesh mesh = generated == null ? source : generated;
                if (filter != null) { filter.sharedMesh = mesh; }
                if (collider != null) { collider.sharedMesh = mesh; }
                if (previous != null) { UnityEngine.Object.Destroy(previous); }
            }

            private Mesh createMesh(float length)
            {
                Mesh mesh = UnityEngine.Object.Instantiate(source);
                Vector3[] verts = source.vertices;
                for (int i = 0; i < verts.Length; i++)
                {
                    verts[i] += axis * ((Vector3.Dot(verts[i], axis) - center) * (length - 1f));
                }
                mesh.vertices = verts;
                Vector3[] normals = source.normals;
                for (int i = 0; i < normals.Length; i++)
                {
                    normals[i] = (normals[i] + axis * (Vector3.Dot(normals[i], axis) * (1f / length - 1f))).normalized;
                }
                mesh.normals = normals;
                Vector4[] tangents = source.tangents;
                for (int i = 0; i < tangents.Length; i++)
                {
                    Vector3 t = tangents[i];
                    t = (t + axis * (Vector3.Dot(t, axis) * (length - 1f))).normalized;
                    tangents[i] = new Vector4(t.x, t.y, t.z, tangents[i].w);
                }
                mesh.tangents = tangents;
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        private class StretchedBox
        {
            public BoxCollider collider;
            public Vector3 size;
            public Vector3 boxCenter;
            public int axis;//index of the local axis closest to the length axis
            public float center;

            public void apply(float length)
            {
                Vector3 s = size;
                Vector3 c = boxCenter;
                s[axis] *= length;
                c[axis] = center + (c[axis] - center) * length;
                collider.size = s;
                collider.center = c;
            }
        }

        private readonly Part part;
        private readonly Transform model;
        private readonly Transform prefabModel;
        private Vector3 axis;//length axis, in prefab world space
        private Vector3 center;//center of the track, in prefab world space
        private float span;//distance between the first and last wheels
        private float endRadius;//average radius of the first and last wheels

        private readonly List<MovedTransform> moved = new List<MovedTransform>();
        private readonly List<StretchedMesh> meshes = new List<StretchedMesh>();
        private readonly List<StretchedBox> boxes = new List<StretchedBox>();
        private SkinnedMeshRenderer trackMesh;
        private Bounds trackBounds;
        private Vector3 trackAxis;

        /// <summary>
        /// Length of the track belt compared to its default length.
        /// </summary>
        public float beltFactor { get; private set; }

        public KSPWheelTrackLength(Part part, KSPWheelBase controller, int smrIndex)
        {
            this.part = part;
            beltFactor = 1f;
            Part prefab = part.partInfo.partPrefab;
            //restrict everything to the model of this part; in the editor any attached parts are children of the part transform
            model = part.transform.FindRecursive("model");
            prefabModel = prefab.transform.FindRecursive("model");

            locateTrack(prefab, controller);

            //original and prefab transforms, in matching order
            List<Transform> transforms = new List<Transform>();
            List<Transform> prefabs = new List<Transform>();

            foreach (KSPWheelBase.KSPWheelData data in controller.wheelData)
            {
                if (data.isExtra) { continue; }
                add(transforms, prefabs, data.wheelColliderName, data.indexInDuplicates);
            }
            locateTrackMesh(transforms, prefabs, smrIndex);
            KSPWheelSuspension[] suspensions = part.GetComponents<KSPWheelSuspension>();
            foreach (KSPWheelSuspension suspension in suspensions)
            {
                add(transforms, prefabs, suspension.suspensionTransform);
            }
            foreach (KSPWheelRotation rotation in part.GetComponents<KSPWheelRotation>())
            {
                add(transforms, prefabs, rotation.wheelMeshName, controller.wheelData[rotation.wheelIndex].indexInDuplicates);
            }
            List<ConstraintData> constraints = new List<ConstraintData>();
            foreach (KSPWheelConstraints module in part.GetComponents<KSPWheelConstraints>())
            {
                constraints.AddRange(module.constraintData);
            }
            foreach (ConstraintData constraint in constraints)
            {
                add(transforms, prefabs, constraint.mover);
                add(transforms, prefabs, constraint.target);
            }

            for (int i = 0; i < transforms.Count; i++)
            {
                if (getMovedParent(transforms[i].parent, transforms) != null) { continue; }//will be moved along with its parent
                Transform reference = prefabs[i];
                //move the target of a strut the same distance as the strut itself, so that the strut does not change angle
                foreach (ConstraintData constraint in constraints)
                {
                    if (!constraint.isLook || constraint.target != transforms[i]) { continue; }
                    Transform moverParent = getMovedParent(constraint.mover, transforms);
                    if (moverParent != null) { reference = prefabs[transforms.IndexOf(moverParent)]; }
                }
                MovedTransform data = new MovedTransform();
                data.transform = transforms[i];
                data.suspension = Array.Find(suspensions, m => m.suspensionTransform == data.transform);
                Transform prefabParent = prefabs[i].parent;
                data.axis = prefabParent.InverseTransformDirection(axis);
                data.position = Vector3.Dot(prefabs[i].localPosition, data.axis);
                float distance = Vector3.Dot(reference.position - center, axis);
                data.offset = Vector3.Dot(prefabParent.InverseTransformVector(axis * distance), data.axis);
                moved.Add(data);
            }
            locateStretchedMeshes(transforms);
        }

        /// <summary>
        /// Default placement of a transform along the length of the track, in the local space of its parent
        /// </summary>
        public struct Placement
        {
            public Vector3 axis;
            public float center;
            public float offset;

            /// <summary>
            /// Returns the position between this and another placement (with the same parent), at the specified track length
            /// </summary>
            public float getPosition(Placement other, float percent, float length)
            {
                return center + Mathf.Lerp(offset, other.offset, percent) * length;
            }

            public Vector3 setPosition(Vector3 current, float position)
            {
                return current + axis * (position - Vector3.Dot(current, axis));
            }
        }

        public Placement getPlacement(Transform transform)
        {
            MovedTransform data = moved.Find(m => m.transform == transform);
            if (data == null) { throw new InvalidOperationException("Transform is not part of the track: " + transform); }
            Placement placement = new Placement();
            placement.axis = data.axis;
            placement.center = data.position - data.offset;
            placement.offset = data.offset;
            return placement;
        }

        /// <summary>
        /// Set the length of the track, as a multiple of its default length
        /// </summary>
        public void apply(float length)
        {
            foreach (MovedTransform data in moved) { data.apply(length); }
            foreach (StretchedMesh data in meshes) { data.apply(length); }
            foreach (StretchedBox data in boxes) { data.apply(length); }
            if (trackMesh != null)
            {
                Bounds bounds = trackBounds;
                Vector3 size = bounds.size;
                bounds.Expand(new Vector3(Mathf.Abs(trackAxis.x) * size.x, Mathf.Abs(trackAxis.y) * size.y, Mathf.Abs(trackAxis.z) * size.z) * Mathf.Max(0f, length - 1f));
                trackMesh.localBounds = bounds;//otherwise the track may disappear when only its ends are on screen
            }
            float ends = Mathf.PI * endRadius;
            beltFactor = (span * length + ends) / (span + ends);
        }

        /// <summary>
        /// Remove the generated meshes.  Should be called when the part is destroyed.
        /// </summary>
        public void destroy()
        {
            foreach (StretchedMesh data in meshes)
            {
                if (data.generated != null) { UnityEngine.Object.Destroy(data.generated); }
            }
        }

        /// <summary>
        /// Finds the axis, center, and length of the track from the positions of the wheel colliders
        /// </summary>
        private void locateTrack(Part prefab, KSPWheelBase controller)
        {
            int len = controller.wheelData.Length;
            while (len > 0 && controller.wheelData[len - 1].isExtra) { len--; }//additional road wheels are always last, and do not exist in the prefab
            Vector3[] positions = new Vector3[len];
            for (int i = 0; i < len; i++)
            {
                positions[i] = prefabModel.FindChildren(controller.wheelData[i].wheelColliderName)[controller.wheelData[i].indexInDuplicates].position;
            }
            int first = 0, last = 0;
            float max = 0f;
            for (int i = 0; i < len; i++)
            {
                for (int k = i + 1; k < len; k++)
                {
                    float dist = (positions[i] - positions[k]).magnitude;
                    if (dist > max) { max = dist; first = i; last = k; }
                }
            }
            if (max <= 0f) { throw new InvalidOperationException("Track must have at least two wheels to adjust its length."); }
            //use the closest axis of the part, as the end wheels may be at different heights
            Vector3 local = prefab.transform.InverseTransformDirection(positions[last] - positions[first]);
            Vector3 snapped = Vector3.zero;
            int index = getLargestAxis(local);
            snapped[index] = Mathf.Sign(local[index]);
            axis = prefab.transform.TransformDirection(snapped).normalized;
            center = (positions[first] + positions[last]) * 0.5f;
            span = Mathf.Abs(Vector3.Dot(positions[last] - positions[first], axis));
            endRadius = (controller.wheelData[first].wheelRadius + controller.wheelData[last].wheelRadius) * 0.5f * part.rescaleFactor;
        }

        private void locateTrackMesh(List<Transform> transforms, List<Transform> prefabs, int smrIndex)
        {
            SkinnedMeshRenderer[] renderers = model.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            SkinnedMeshRenderer[] prefabRenderers = prefabModel.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (smrIndex >= renderers.Length || smrIndex >= prefabRenderers.Length) { return; }
            trackMesh = renderers[smrIndex];
            trackBounds = prefabRenderers[smrIndex].localBounds;
            Transform space = prefabRenderers[smrIndex].rootBone == null ? prefabRenderers[smrIndex].transform : prefabRenderers[smrIndex].rootBone;
            trackAxis = space.InverseTransformDirection(axis);
            Transform[] bones = trackMesh.bones;
            foreach (Transform bone in bones)
            {
                if (bone == null) { continue; }
                //skip any root bone, as it would move everything else with it
                if (Array.Exists(bones, m => m != null && m != bone && m.IsChildOf(bone))) { continue; }
                add(transforms, prefabs, bone);
            }
        }

        private void locateStretchedMeshes(List<Transform> transforms)
        {
            foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                Transform prefab = getStaticPrefab(filter.transform, transforms);
                MeshFilter prefabFilter = prefab == null ? null : prefab.GetComponent<MeshFilter>();
                if (prefabFilter == null) { continue; }
                StretchedMesh data = createStretchedMesh(prefab, prefabFilter.sharedMesh);
                if (data != null) { data.filter = filter; meshes.Add(data); }
            }
            foreach (MeshCollider collider in model.GetComponentsInChildren<MeshCollider>(true))
            {
                Transform prefab = getStaticPrefab(collider.transform, transforms);
                MeshCollider prefabCollider = prefab == null ? null : prefab.GetComponent<MeshCollider>();
                if (prefabCollider == null) { continue; }
                StretchedMesh data = createStretchedMesh(prefab, prefabCollider.sharedMesh);
                if (data != null) { data.collider = collider; meshes.Add(data); }
            }
            foreach (BoxCollider collider in model.GetComponentsInChildren<BoxCollider>(true))
            {
                Transform prefab = getStaticPrefab(collider.transform, transforms);
                BoxCollider prefabCollider = prefab == null ? null : prefab.GetComponent<BoxCollider>();
                if (prefabCollider == null) { continue; }
                StretchedBox data = new StretchedBox();
                data.collider = collider;
                data.size = prefabCollider.size;
                data.boxCenter = prefabCollider.center;
                data.axis = getLargestAxis(prefab.InverseTransformDirection(axis));
                data.center = prefab.InverseTransformPoint(center)[data.axis];
                boxes.Add(data);
            }
        }

        private StretchedMesh createStretchedMesh(Transform prefab, Mesh source)
        {
            if (source == null) { return null; }
            if (!source.isReadable)
            {
                MonoBehaviour.print("KSPWheel: Cannot adjust the length of mesh " + source.name + " on part " + part.name + ", as it is not readable.");
                return null;
            }
            StretchedMesh data = new StretchedMesh();
            data.source = source;
            data.axis = prefab.InverseTransformDirection(axis);
            data.center = Vector3.Dot(prefab.InverseTransformPoint(center), data.axis);
            return data;
        }

        /// <summary>
        /// Returns the prefab version of the input transform, or null if the transform will be moved rather than stretched
        /// </summary>
        private Transform getStaticPrefab(Transform transform, List<Transform> transforms)
        {
            return getMovedParent(transform, transforms) != null ? null : getPrefabTransform(transform);
        }

        /// <summary>
        /// Returns the closest transform that will be moved, starting from and including the input transform
        /// </summary>
        private Transform getMovedParent(Transform transform, List<Transform> transforms)
        {
            Transform result = null;
            while (transform != null && transform != model)
            {
                if (transforms.Contains(transform)) { result = transform; }//keep looking, only the topmost is actually moved
                transform = transform.parent;
            }
            return result;
        }

        private void add(List<Transform> transforms, List<Transform> prefabs, string name, int index)
        {
            if (string.IsNullOrEmpty(name)) { return; }
            Transform[] found = model.FindChildren(name);
            if (index < found.Length) { add(transforms, prefabs, found[index]); }
        }

        private void add(List<Transform> transforms, List<Transform> prefabs, Transform transform)
        {
            if (transform == null || transforms.Contains(transform)) { return; }
            Transform prefab = getPrefabTransform(transform);
            if (prefab == null) { return; }
            transforms.Add(transform);
            prefabs.Add(prefab);
        }

        /// <summary>
        /// Finds the transform with the same path in the part prefab.  Will be null for transforms that were created after the part was loaded.
        /// </summary>
        private Transform getPrefabTransform(Transform transform)
        {
            if (transform == model) { return prefabModel; }
            if (transform == null || transform.parent == null) { return null; }
            Transform prefabParent = getPrefabTransform(transform.parent);
            if (prefabParent == null) { return null; }
            int index = 0;//index among siblings with the same name
            foreach (Transform sibling in transform.parent)
            {
                if (sibling == transform) { break; }
                if (sibling.name == transform.name) { index++; }
            }
            foreach (Transform child in prefabParent)
            {
                if (child.name == transform.name && index-- == 0) { return child; }
            }
            return null;
        }

        private static int getLargestAxis(Vector3 vector)
        {
            float x = Mathf.Abs(vector.x), y = Mathf.Abs(vector.y), z = Mathf.Abs(vector.z);
            return x >= y && x >= z ? 0 : y >= z ? 1 : 2;
        }

    }
}
