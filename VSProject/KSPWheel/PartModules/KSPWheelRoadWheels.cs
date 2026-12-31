using System;
using System.Collections.Generic;
using UnityEngine;

namespace KSPWheel
{
    /// <summary>
    /// Changes the number of road wheels of a track.  Road wheels are the wheels that have a KSPWheelSuspension module; any others (e.g. raised end wheels) are not changed.<para/>
    /// The road wheels are spaced evenly between the default positions of the first and last road wheel.<para/>
    /// The model only has track bones for the default wheels, so the bones stay evenly spaced, and use the suspension position of the closest wheels.
    /// The visible wheels are copies of the default wheels.  Nothing is changed while the default number of wheels is used.
    /// </summary>
    public class KSPWheelRoadWheels
    {
        private const string VISUAL_NAME = "KSPWheelRoadWheel";
        private const string COLLIDER_NAME = "KSPWheelExtraWheel";
        private const float DIAMETER = 1.704f;//visible diameter of a wheel, compared to the radius of its collider (which includes the track)

        /// <summary>
        /// A visible copy of one of the default wheels
        /// </summary>
        private class VisualWheel
        {
            public Transform transform;
            public KSPWheelSuspension source;
            public Transform[] children;
            public Transform[] sourceChildren;
            public Renderer[] renderers;
            public Renderer[] sourceRenderers;
        }

        private readonly Part part;
        private readonly Transform model;
        private readonly KSPWheelBase controller;
        private readonly List<KSPWheelSuspension> suspensions = new List<KSPWheelSuspension>();//default road wheels, sorted by position along the track
        private readonly List<int> requiredWheels = new List<int>();//wheels that are used by other modules, and may not be removed
        private readonly float span;//default distance between the first and last road wheels, unscaled
        private readonly float diameter;//unscaled

        private List<KSPWheelBase.KSPWheelData> wheels;//flight only, wheels that are in use, sorted by position along the track
        private VisualWheel[] visuals = new VisualWheel[0];
        private float[] offsets = new float[0];
        private KSPWheelTrackLength track;
        private float length = 1f;
        private float syncTime = 0f;

        public int count { get; private set; }

        public int defaultCount { get { return suspensions.Count; } }

        public KSPWheelRoadWheels(Part part, KSPWheelBase controller, List<KSPWheelBase.KSPWheelData> wheelData)
        {
            this.part = part;
            this.controller = controller;
            model = part.transform.FindRecursive("model");
            removeCopies();

            Transform prefab = part.partInfo.partPrefab.transform.FindRecursive("model");
            Dictionary<KSPWheelSuspension, Vector3> positions = new Dictionary<KSPWheelSuspension, Vector3>();
            foreach (KSPWheelSuspension suspension in part.GetComponents<KSPWheelSuspension>())
            {
                KSPWheelBase.KSPWheelData data = wheelData[suspension.wheelIndex];
                positions.Add(suspension, prefab.FindChildren(data.wheelColliderName)[data.indexInDuplicates].position);
                suspensions.Add(suspension);
            }
            if (suspensions.Count < 3) { throw new InvalidOperationException("Track must have at least three wheels with suspension to change the number of wheels."); }

            //sort from one end to the other
            KSPWheelSuspension end = suspensions[0];
            foreach (KSPWheelSuspension suspension in suspensions)
            {
                if ((positions[suspension] - positions[suspensions[0]]).magnitude > (positions[end] - positions[suspensions[0]]).magnitude) { end = suspension; }
            }
            suspensions.Sort((a, b) => (positions[a] - positions[end]).magnitude.CompareTo((positions[b] - positions[end]).magnitude));
            span = (positions[suspensions[0]] - positions[suspensions[suspensions.Count - 1]]).magnitude / part.rescaleFactor;
            diameter = wheelData[suspensions[0].wheelIndex].wheelRadius * DIAMETER;

            foreach (KSPWheelSubmodule module in part.GetComponents<KSPWheelSubmodule>())
            {
                if (module is KSPWheelSuspension || requiredWheels.Contains(module.wheelIndex)) { continue; }
                if (suspensions.Exists(m => m.wheelIndex == module.wheelIndex)) { requiredWheels.Add(module.wheelIndex); }
            }
            count = defaultCount;
        }

        /// <summary>
        /// Returns the largest number of wheels that fit without touching each other
        /// </summary>
        public int getMaxCount(float trackLength, float limit)
        {
            return Mathf.Max(getMinCount(0), Mathf.Min(Mathf.FloorToInt(limit), Mathf.FloorToInt(span * trackLength / diameter) + 1));
        }

        /// <summary>
        /// Returns the smallest number of wheels that can be used
        /// </summary>
        public int getMinCount(float limit)
        {
            return Mathf.Max(Mathf.CeilToInt(limit), Mathf.Max(2, requiredWheels.Count));
        }

        /// <summary>
        /// Flight only.  Adds or disables wheels.  Must be called before the wheels are initialized by the controller.
        /// The default wheels are never removed from the list, as other modules refer to them by index.
        /// </summary>
        public void setupWheels(List<KSPWheelBase.KSPWheelData> wheelData, int newCount)
        {
            count = newCount;
            if (count == defaultCount) { return; }
            List<int> active = new List<int>();
            if (count > defaultCount)
            {
                foreach (KSPWheelSuspension suspension in suspensions) { active.Add(suspension.wheelIndex); }
            }
            else
            {
                active.AddRange(requiredWheels);
                foreach (KSPWheelSuspension suspension in suspensions)
                {
                    if (active.Count < count && !active.Contains(suspension.wheelIndex)) { active.Add(suspension.wheelIndex); }
                }
            }
            wheels = new List<KSPWheelBase.KSPWheelData>();
            foreach (KSPWheelSuspension suspension in suspensions)//in order of position
            {
                KSPWheelBase.KSPWheelData data = wheelData[suspension.wheelIndex];
                data.active = active.Contains(suspension.wheelIndex);
                if (data.active) { wheels.Add(data); }
            }
            KSPWheelBase.KSPWheelData template = wheels[0];
            Transform templateTransform = model.FindChildren(template.wheelColliderName)[template.indexInDuplicates];
            for (int i = defaultCount; i < count; i++)
            {
                GameObject extra = new GameObject(COLLIDER_NAME + i);
                extra.layer = templateTransform.gameObject.layer;
                extra.transform.SetParent(templateTransform.parent, false);
                extra.transform.localPosition = templateTransform.localPosition;
                extra.transform.localRotation = templateTransform.localRotation;
                extra.transform.localScale = templateTransform.localScale;
                KSPWheelBase.KSPWheelData data = new KSPWheelBase.KSPWheelData(template, extra.transform);
                wheels.Add(data);
                wheelData.Add(data);
            }
            //keep the total strength of the suspension the same
            float share = (float)defaultCount / count;
            for (int i = 0; i < wheels.Count; i++)
            {
                wheels[i].loadShare *= share;
                wheels[i].slot = i;
            }
        }

        /// <summary>
        /// Editor only.  Changes the number of visible wheels.  apply() must be called afterwards.
        /// </summary>
        public void setCount(int newCount)
        {
            count = newCount;
        }

        /// <summary>
        /// Update the wheels for the current count and track length.  Must be called after the length has been applied to the track.
        /// </summary>
        public void apply(KSPWheelTrackLength track, float length)
        {
            this.track = track;
            this.length = length;
            if (visuals.Length != (count == defaultCount ? 0 : count))
            {
                removeCopies();
                if (count != defaultCount) { createVisuals(); }
                part.ResetModelRenderersCache();
                part.ResetModelMeshRenderersCache();
            }
            foreach (KSPWheelSuspension suspension in suspensions)
            {
                //only hide the renderers, rather than disabling the objects, as the track bones and constraints are still in use
                foreach (Renderer renderer in suspension.suspensionTransform.GetComponentsInChildren<Renderer>(true)) { renderer.enabled = count == defaultCount; }
            }
            if (count == defaultCount) { return; }
            if (wheels != null)
            {
                KSPWheelTrackLength.Placement first = track.getPlacement(getCollider(0));
                KSPWheelTrackLength.Placement last = track.getPlacement(getCollider(defaultCount - 1));
                for (int i = 0; i < count; i++)
                {
                    wheels[i].wheelTransform = wheels[i].wheelTransform == null ? model.FindChildren(wheels[i].wheelColliderName)[wheels[i].indexInDuplicates] : wheels[i].wheelTransform;
                    wheels[i].wheelTransform.localPosition = first.setPosition(wheels[i].wheelTransform.localPosition, first.getPosition(last, getPercent(i, count), length));
                }
            }
            update();
        }

        /// <summary>
        /// Update the position of the visible wheels and track bones.  Must be called every frame, after the suspension modules have updated.
        /// </summary>
        public void update()
        {
            if (visuals.Length == 0) { return; }
            for (int i = 0; i < count; i++) { offsets[i] = getOffset(i); }

            KSPWheelTrackLength.Placement first = track.getPlacement(suspensions[0].suspensionTransform);
            KSPWheelTrackLength.Placement last = track.getPlacement(suspensions[defaultCount - 1].suspensionTransform);
            bool sync = HighLogic.LoadedSceneIsEditor || syncTime < 5f;
            syncTime += Time.deltaTime;
            for (int i = 0; i < count; i++)
            {
                VisualWheel visual = visuals[i];
                visual.transform.localPosition = first.setPosition(visual.source.defaultPos, first.getPosition(last, getPercent(i, count), length));
                visual.transform.position -= visual.source.suspensionTransform.TransformDirection(visual.source.suspensionAxis) * offsets[i];
                for (int k = 0; k < visual.children.Length; k++)//rotation of wheels and struts
                {
                    visual.children[k].localRotation = visual.sourceChildren[k].localRotation;
                }
                if (sync)//texture and recolor mods only know about the default wheels
                {
                    for (int k = 0; k < visual.renderers.Length; k++)
                    {
                        if (visual.renderers[k].sharedMaterial != visual.sourceRenderers[k].sharedMaterial) { visual.renderers[k].sharedMaterial = visual.sourceRenderers[k].sharedMaterial; }
                    }
                }
            }
            for (int i = 0; i < defaultCount; i++)
            {
                KSPWheelSuspension suspension = suspensions[i];
                float slot = getPercent(i, defaultCount) * (count - 1);
                int index = Mathf.Min((int)slot, count - 2);
                float offset = Mathf.Lerp(offsets[index], offsets[index + 1], slot - index);
                suspension.suspensionTransform.localPosition = suspension.defaultPos;
                suspension.suspensionTransform.position -= suspension.suspensionTransform.TransformDirection(suspension.suspensionAxis) * offset;
            }
        }

        private static float getPercent(int index, int count)
        {
            return (float)index / (count - 1);
        }

        private Transform getCollider(int index)
        {
            KSPWheelBase.KSPWheelData data = controller.wheelData[suspensions[index].wheelIndex];
            return model.FindChildren(data.wheelColliderName)[data.indexInDuplicates];
        }

        /// <summary>
        /// Returns the distance to move the wheel down from its default position; see KSPWheelSuspension
        /// </summary>
        private float getOffset(int index)
        {
            KSPWheelBase.KSPWheelData data = wheels == null ? controller.wheelData[suspensions[0].wheelIndex] : wheels[index];
            float offset = suspensions[0].suspensionOffset * part.rescaleFactor * controller.scale;
            if (data.wheel != null && controller.wheelState != KSPWheelState.BROKEN) { offset += data.wheel.length - data.wheel.compressionDistance; }
            return offset;
        }

        private void createVisuals()
        {
            visuals = new VisualWheel[count];
            offsets = new float[count];
            syncTime = 0f;
            for (int i = 0; i < count; i++)
            {
                //copy the default wheel closest to the new position, but avoid the center one as its strut may be different
                float slot = getPercent(i, count) * (defaultCount - 1);
                int index = Mathf.RoundToInt(slot);
                float center = (defaultCount - 1) * 0.5f;
                if (index == center && Mathf.Abs(slot - center) > 0.01f) { index += slot < center ? -1 : 1; }

                VisualWheel visual = new VisualWheel();
                visual.source = suspensions[index];
                Transform source = visual.source.suspensionTransform;
                GameObject copy = UnityEngine.Object.Instantiate(source.gameObject);
                copy.name = VISUAL_NAME + i;
                visual.transform = copy.transform;
                visual.transform.SetParent(source.parent, false);
                visual.transform.localRotation = source.localRotation;
                visual.transform.localScale = source.localScale;
                visual.children = copy.GetComponentsInChildren<Transform>(true);
                visual.sourceChildren = source.GetComponentsInChildren<Transform>(true);
                visual.renderers = copy.GetComponentsInChildren<Renderer>(true);
                visual.sourceRenderers = source.GetComponentsInChildren<Renderer>(true);
                foreach (Renderer renderer in visual.renderers) { renderer.enabled = true; }
                visuals[i] = visual;
            }
        }

        /// <summary>
        /// Removes the visible wheels, including any that were copied along with the part in the editor
        /// </summary>
        private void removeCopies()
        {
            foreach (Transform transform in model.GetComponentsInChildren<Transform>(true))
            {
                if (transform != null && transform.name.StartsWith(VISUAL_NAME)) { UnityEngine.Object.DestroyImmediate(transform.gameObject); }
            }
            visuals = new VisualWheel[0];
        }

    }
}
