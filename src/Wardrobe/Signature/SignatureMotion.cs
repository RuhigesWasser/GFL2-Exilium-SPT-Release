using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // One instance per preview. Never playback against an EFT actor or shared clip clock.
    internal sealed partial class OriginalRig
    {
        private SignatureMotion signatureMotion, signatureInspection;
        private bool hasInspection, playingInspection;
        private SignatureMotion CurrentSignature => playingInspection ? signatureInspection : signatureMotion;
        internal bool CanInspectSignature => signatureActive && hasInspection;
        internal string RefitModelName => motion?.SourceModel;

        internal bool InspectSignature()
        {
            if (!CanInspectSignature) return false;
            if (signatureInspection == null)
                signatureInspection = SignatureMotion.Load(motion, ".inspect.bin");
            if (signatureInspection == null)
            {
                hasInspection = false;
                return false;
            }
            playingInspection = true;
            signatureStart = Time.unscaledTime;
            signatureTime = 0f;
            return true;
        }

        private bool signatureChecked, signatureActive;
        private float signatureStart, signatureTime;
        internal Transform SignatureAnchor { get; private set; }

        internal void ReplaySignature()
        {
            if (signatureActive)
            {
                playingInspection = false;
                signatureStart = Time.unscaledTime;
                signatureTime = 0f;
            }
        }

        internal void EndRefitMotion()
        {
            if (!signatureActive) return;
            playingInspection = false;
            signatureActive = false;
            if (SignatureAnchor != null) SignatureAnchor.gameObject.SetActive(false);
            // The normal pose pipeline restores its gameplay basis and mount on exit.
            fullPresentationLast = true;
        }

        internal void PoseSignature(bool enabled)
        {
            if (!enabled || !portrait || !FullPresentation || WearsTarkovGear || !Alive)
            {
                EndRefitMotion();
                Pose();
                return;
            }
            if (!signatureActive)
            {
                if (!signatureChecked)
                {
                    signatureChecked = true;
                    signatureMotion = SignatureMotion.Load(motion);
                    hasInspection = signatureMotion != null && SignatureMotion.HasInspection(motion);
                    if (signatureMotion != null && (signatureMotion.HasAnchor || hasInspection))
                    {
                        SignatureAnchor = new GameObject("Refit prop root").transform;
                        SignatureAnchor.SetParent(holder.transform, false);
                    }
                }
                if (mountRoot != null) mountRoot.SetParent(mountParent, false);
                ClearWeaponShift();
                secondaryPhysics?.ResetState();
                PresentationActive = fullPresentationLast = signatureActive = true;
                ReplaySignature();
            }
            signatureTime = Mathf.Max(0f, Time.unscaledTime - signatureStart);
            var clip = CurrentSignature;
            float loopTime = signatureTime - (clip?.Duration ?? 0f);
            if (loopTime < 0f)
            {
                clip.SampleEntrance(signatureTime, animatedJoints, SignatureAnchor);
                return;
            }

            // PresentationMotion normally adds root motion to the current host pelvis.
            // These absolute preview clips require a stable bind basis on *every* frame.
            var tracks = motion.Tracks;
            for (int i = 0; i < tracks.Length; ++i)
            {
                if (tracks[i].Mode != 3) continue;
                animatedJoints[i].localPosition = tracks[i].RestPosition;
                animatedJoints[i].localRotation = tracks[i].RestRotation;
            }
            motion.ApplyPose(animatedJoints, true, loopTime, true, true);
            clip?.SampleLoop(loopTime, animatedJoints, SignatureAnchor);
            if (playingInspection && loopTime >= .10f)
            {
                // Continue the same idle phase, using the original prop visibility and idle tracks.
                playingInspection = false;
                signatureTime = signatureMotion.Duration + loopTime;
                signatureStart = Time.unscaledTime - signatureTime;
            }
        }

        internal bool ApplySignatureFace(SkinnedMeshRenderer renderer, float[] weights)
        {
            if (!signatureActive || !portrait || renderer == null || weights == null || weights.Length != motion.ShapeCount)
                return false;
            var clip = CurrentSignature;
            float loopTime = signatureTime - (clip?.Duration ?? 0f);
            if (loopTime < 0f)
                clip.SampleFace(signatureTime, renderer, weights);
            else
                motion.ApplyFace(renderer, true, loopTime, weights);
            return true;
        }
    }

    internal sealed partial class SignatureMotion
    {
        private const int Stride = 10;
        private readonly int count, loopCount;
        private readonly float loopDuration;
        private readonly float[] weights, entranceAnchor, loopAnchor;
        private readonly float[][] tracks;
        private readonly string[] channels;
        private Mesh compatibleMesh;
        internal float Duration { get; }
        internal bool HasAnchor => entranceAnchor != null;

        private static string ClipPath(string model, string extension)
        {
            string location = DestroyerAppearance.Instance?.Info.Location ?? typeof(SignatureMotion).Assembly.Location;
            return Path.Combine(Path.GetDirectoryName(location), "SignatureMotion", model + extension);
        }

        internal static bool HasInspection(PresentationMotion owner) =>
            File.Exists(ClipPath(owner.SourceModel, ".inspect.bin"));

        internal static SignatureMotion Load(PresentationMotion owner, string extension = ".bin")
        {
            string model = owner.SourceModel;
            if (string.IsNullOrEmpty(model) || Path.GetFileName(model) != model) return null;
            try
            {
                string path = ClipPath(model, extension);
                if (!File.Exists(path)) return null;
                using (var input = new BinaryReader(CompressedStream.OpenRead(path)))
                    return new SignatureMotion(input, owner);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Refit] Falling back to the packaged barracks idle for " + model + ". " + ex.Message);
                return null;
            }
        }

        private static string ReadName(BinaryReader input)
        {
            int n = input.ReadUInt16();
            if (n == 0 || n > 512) throw new InvalidDataException("Invalid channel name.");
            return Encoding.UTF8.GetString(input.ReadBytes(n));
        }

        private static float[] ReadSamples(BinaryReader input, int n)
        {
            int length = checked(n * 4);
            if (input.BaseStream.Length - input.BaseStream.Position < length)
                throw new EndOfStreamException();
            byte[] raw = input.ReadBytes(length);
            var values = new float[n];
            Buffer.BlockCopy(raw, 0, values, 0, length);
            for (int i = 0; i < values.Length; ++i)
                if (float.IsInfinity(values[i]) || float.IsNaN(values[i]))
                    throw new InvalidDataException("Invalid animation sample.");
            return values;
        }

        private SignatureMotion(BinaryReader input, PresentationMotion owner)
        {
            if (Encoding.ASCII.GetString(input.ReadBytes(8)) != "GF2BAR01" || ReadName(input) != owner.SourceModel ||
                input.ReadInt32() != owner.Tracks.Length || input.ReadInt32() != owner.ShapeCount)
                throw new InvalidDataException("Incompatible costume motion.");
            count = input.ReadInt32();
            loopCount = input.ReadInt32();
            Duration = input.ReadSingle();
            loopDuration = input.ReadSingle();
            if (count < 2 || count > 3601 || loopCount < 2 || loopCount > 3601 ||
                !(Duration > 0 && Duration <= 60 && loopDuration > 0 && loopDuration <= 60))
                throw new InvalidDataException("Invalid motion clock.");
            bool anchor = input.ReadBoolean();
            tracks = new float[owner.Tracks.Length][];
            for (int i = 0; i < tracks.Length; ++i)
                if (ReadName(input) != owner.Tracks[i].Name)
                    throw new InvalidDataException("Incompatible costume skeleton.");
            channels = new string[owner.ShapeCount];
            for (int i = 0; i < channels.Length; ++i) channels[i] = ReadName(input);
            weights = ReadSamples(input, channels.Length * count);
            if (anchor)
            {
                entranceAnchor = ReadSamples(input, count * Stride);
                loopAnchor = ReadSamples(input, loopCount * Stride);
            }
            for (int i = 0; i < tracks.Length; ++i)
                tracks[i] = ReadSamples(input, input.ReadBoolean() ? count * Stride : Stride);
            if (input.BaseStream.Position != input.BaseStream.Length)
                throw new InvalidDataException("Trailing motion data.");
        }

        private static Vector3 Position(float[] samples, int i) =>
            new Vector3(samples[i], samples[i + 1], samples[i + 2]);
        private static Quaternion Rotation(float[] samples, int i) =>
            new Quaternion(samples[i + 3], samples[i + 4], samples[i + 5], samples[i + 6]).normalized;

        private static void Apply(Transform target, float[] samples, int index, float t)
        {
            int a = samples.Length == Stride ? 0 : index * Stride;
            int b = samples.Length == Stride ? 0 : a + Stride;
            target.localPosition = Vector3.LerpUnclamped(Position(samples, a), Position(samples, b), t);
            target.localRotation = Quaternion.SlerpUnclamped(Rotation(samples, a), Rotation(samples, b), t);
            target.localScale = Vector3.LerpUnclamped(Position(samples, a + 7), Position(samples, b + 7), t);
        }

        private static void BlendFromEnd(Transform target, float[] samples, float t)
        {
            int i = samples.Length - Stride;
            target.localPosition = Vector3.LerpUnclamped(Position(samples, i), target.localPosition, t);
            target.localRotation = Quaternion.SlerpUnclamped(Rotation(samples, i), target.localRotation, t);
            target.localScale = Vector3.LerpUnclamped(Position(samples, i + 7), target.localScale, t);
        }

        private static bool OnStage(float[] samples, int index)
        {
            int i = index * Stride;
            return Mathf.Abs(samples[i]) < 4f && Mathf.Abs(samples[i + 1]) < 4f && Mathf.Abs(samples[i + 2]) < 4f;
        }

        private static void ApplyAnchor(Transform anchor, float[] samples, int left, float t)
        {
            if (anchor == null) return;
            // Off-stage keyframes are visibility cuts. Interpolating their translation
            // into the set would briefly send the prop through the whole camera view.
            bool a = samples != null && OnStage(samples, left);
            bool b = samples != null && OnStage(samples, left + 1);
            bool visible = t < .5f ? a : b;
            if (visible) Apply(anchor, samples, left, a == b ? t : a ? 0f : 1f);
            if (anchor.gameObject.activeSelf != visible) anchor.gameObject.SetActive(visible);
        }

        internal void SampleEntrance(float time, Transform[] joints, Transform anchor)
        {
            float frame = time / Duration * (count - 1);
            int left = Mathf.Min((int)frame, count - 2);
            for (int i = 0; i < tracks.Length; ++i)
                Apply(joints[i], tracks[i], left, frame - left);
            ApplyAnchor(anchor, entranceAnchor, left, frame - left);
        }

        internal void SampleLoop(float time, Transform[] joints, Transform anchor)
        {
            float frame = Mathf.Repeat(time, loopDuration) / loopDuration * (loopCount - 1);
            int left = Mathf.Min((int)frame, loopCount - 2);
            ApplyAnchor(anchor, loopAnchor, left, frame - left);
            if (time >= .10f) return;
            // A few shared outfits finish the entrance on a slightly different stance.
            float t = Mathf.SmoothStep(0, 1, time / .10f);
            for (int i = 0; i < tracks.Length; ++i)
                BlendFromEnd(joints[i], tracks[i], t);
            if (anchor != null && HasAnchor && anchor.gameObject.activeSelf && OnStage(entranceAnchor, count - 1))
                BlendFromEnd(anchor, entranceAnchor, t);
        }

        internal void SampleFace(float time, SkinnedMeshRenderer target, float[] last)
        {
            var mesh = target.sharedMesh;
            if (mesh == null) return;
            if (mesh != compatibleMesh)
            {
                if (mesh.blendShapeCount != channels.Length) return;
                for (int i = 0; i < channels.Length; ++i)
                    if (mesh.GetBlendShapeName(i) != channels[i]) return;
                compatibleMesh = mesh;
            }
            float frame = time / Duration * (count - 1);
            int left = Mathf.Min((int)frame, count - 2);
            for (int i = 0; i < channels.Length; ++i)
            {
                int a = left * channels.Length + i;
                float w = Mathf.LerpUnclamped(weights[a], weights[a + channels.Length], frame - left);
                if (Mathf.Abs(last[i] - w) < .0001f) continue;
                target.SetBlendShapeWeight(i, w);
                last[i] = w;
            }
        }
    }
}
