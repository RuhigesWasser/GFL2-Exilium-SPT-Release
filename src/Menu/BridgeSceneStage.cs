using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using Comfort.Common;
using EFT.Settings;
using EFT.Settings.Sound;
using EFT.UI;
using EFT.UI.Matchmaker;
using EFT.UI.Screens;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RootMotion.FinalIK;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Rendering;
using UnityEngine.Sprites;
using UnityEngine.UI;

namespace Gfl2.MainMenu;

internal sealed partial class BridgeSceneStage : MonoBehaviour
{
	private sealed class AccessoryFit
	{
		private sealed class Link
		{
			public string bone;

			public string socket;
		}

		private sealed class Plan
		{
			public string model;

			public string clip;

			public string hands;

			public Link[] parts;

			public Cable cable;
		}

		private sealed class Cable
		{
			public string unit;

			public string cord;

			public string arm;

			public string joint;

			public float[] window;

			public float[] turn;

			public float[] offset;

			public float roll;

			public float drop;

			private Transform radio;

			private Transform wire;

			private Transform shoulder;

			private Transform elbow;

			private Vector3 axis;

			private Vector3 bend;

			internal void Bind(string[] names, Transform[] bones, List<Carrier> fit)
			{
				radio = bones[Array.IndexOf(names, unit)];
				wire = bones[Array.IndexOf(names, cord)];
				shoulder = bones[Array.IndexOf(names, arm)];
				elbow = bones[Array.IndexOf(names, joint)];
				if (!fit.Exists((Carrier c) => c.Part == radio && c.Seat == shoulder) || wire.parent != radio || !elbow.IsChildOf(shoulder) || window.Length != 4 || !(window[0] < window[1]) || !(window[1] <= window[2]) || !(window[2] < window[3]))
				{
					throw new InvalidDataException("Bad radio attachment");
				}
				axis = Pos27(turn);
				bend = Pos27(offset) * 0.001f;
			}

			internal void Route(float t)
			{
				if (!(t <= window[0]) && !(t >= window[3]))
				{
					float num = EaseSelection(Mathf.InverseLerp(window[0], window[1], t)) * (1f - EaseSelection(Mathf.InverseLerp(window[2], window[3], t)));
					Vector3 normalized = (elbow.position - shoulder.position).normalized;
					Quaternion quaternion = Quaternion.AngleAxis(roll * num, normalized);
					Vector3 position = shoulder.position + quaternion * (radio.position - shoulder.position) + normalized * (num * drop * 0.001f * shoulder.lossyScale.x);
					radio.SetPositionAndRotation(position, quaternion * radio.rotation * Quaternion.AngleAxis(axis.magnitude * num, axis));
					wire.localPosition += bend * num;
				}
			}
		}

		private struct Carrier
		{
			public int Index;

			public Transform Part;

			public Transform Seat;

			public Vector3 Offset;

			public Quaternion Rotation;
		}

		private readonly Carrier[] _links;

		private readonly Cable _lead;

		private AccessoryFit(Carrier[] links, Cable lead)
		{
			_links = links;
			_lead = lead;
		}

		internal static AccessoryFit Bind(Transform[] bones, FaceTrack track, ResidentOutfit wardrobe, string directory)
		{
			Passage passageData = track.PassageData;
			if (passageData == null)
			{
				return null;
			}
			try
			{
				string path = Path.Combine(directory, "resident-attachments.json");
				if (!File.Exists(path))
				{
					return null;
				}
				Dictionary<string, Plan> dictionary = JsonConvert.DeserializeObject<Dictionary<string, Plan>>(File.ReadAllText(path));
				FaceInfo info = track.Info;
				if (!dictionary.TryGetValue(passageData.Binding, out var value))
				{
					return null;
				}
				if (value.model != info.model || value.clip != info.clip || value.parts == null || string.IsNullOrEmpty(value.hands))
				{
					throw new InvalidDataException("Wrong recorded appearance");
				}
				string hands = value.hands;
				foreach (char c in hands)
				{
					int num = Array.IndexOf(info.joints, "Scapula_" + c);
					if (num < 0 || !passageData.Authored(num))
					{
						return null;
					}
				}
				List<Carrier> list = new List<Carrier>();
				Link[] parts = value.parts;
				foreach (Link link in parts)
				{
					int num2 = Array.IndexOf(info.joints, link.bone);
					int num3 = Array.IndexOf(info.joints, link.socket);
					if (num2 < 0 || num3 < 0 || !bones[num2] || !bones[num3] || bones[num3].IsChildOf(bones[num2]) || passageData.Authored(num2) || wardrobe.Stowed(link.bone) || wardrobe.Stowed(link.socket) || Array.IndexOf(wardrobe.Protected, num2) >= 0)
					{
						throw new InvalidDataException("Incompatible socket " + link.bone);
					}
					list.Add(new Carrier
					{
						Index = num2,
						Part = bones[num2],
						Seat = bones[num3]
					});
				}
				list.Sort((Carrier a, Carrier b) => a.Index.CompareTo(b.Index));
				value.cable?.Bind(info.joints, bones, list);
				return new AccessoryFit(list.ToArray(), value.cable);
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("[Contact] Costume fit skipped " + passageData.Binding + " " + ex.Message);
				return null;
			}
		}

		internal void Capture()
		{
			for (int i = 0; i < _links.Length; i++)
			{
				ref Carrier reference = ref _links[i];
				reference.Offset = reference.Seat.InverseTransformPoint(reference.Part.position);
				reference.Rotation = Quaternion.Inverse(reference.Seat.rotation) * reference.Part.rotation;
			}
		}

		internal void Apply(RestJoint[] resident, float clock)
		{
			for (int i = 0; i < _links.Length; i++)
			{
				ref Carrier reference = ref _links[i];
				if (reference.Part.parent == reference.Seat)
				{
					resident[reference.Index].Restore(reference.Part);
					continue;
				}
				reference.Part.SetPositionAndRotation(reference.Seat.TransformPoint(reference.Offset), reference.Seat.rotation * reference.Rotation);
				reference.Part.localScale = resident[reference.Index].Scale;
			}
			_lead?.Route(clock);
		}
	}

	private sealed class OpticMotion
	{
		private sealed class Track
		{
			internal readonly int Frames;

			internal readonly float Duration;

			internal readonly Vector3[] Position;

			internal readonly Quaternion[] Rotation;

			internal Track(BinaryReader r)
			{
				Frames = r.ReadInt32();
				Duration = r.ReadSingle();
				if (Frames < 2 || Frames > 512 || !(Duration > 0.1f) || !(Duration < 8.5f) || Mathf.Abs((float)(Frames - 1) - 60f * Duration) > 0.01f)
				{
					throw new InvalidDataException("Optic timing");
				}
				Position = new Vector3[Frames * 13];
				Rotation = new Quaternion[Position.Length];
				for (int i = 0; i < Position.Length; i++)
				{
					Position[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
					Quaternion quaternion = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
					if (!(Position[i].sqrMagnitude < 4f) || !(Mathf.Abs(Quaternion.Dot(quaternion, quaternion) - 1f) < 0.0001f))
					{
						throw new InvalidDataException("Optic transform");
					}
					Rotation[i] = quaternion;
				}
			}
		}

		internal const int Count = 13;

		internal readonly Vector3 Pivot;

		internal readonly byte[] Map;

		private readonly Track idle;

		private readonly Track hint;

		internal readonly Vector3[] Shift = new Vector3[13];

		internal readonly Quaternion[] Turn = new Quaternion[13];

		private float elapsed;

		internal float HintWeight;

		internal float Sweep { get; private set; }

		internal OpticMotion(string path, int vertices)
		{
			using BinaryReader binaryReader = new BinaryReader(File.OpenRead(path));
			if (Encoding.ASCII.GetString(binaryReader.ReadBytes(8)) != "BRANT001" || binaryReader.ReadInt32() != vertices || binaryReader.ReadInt32() != 13)
			{
				throw new InvalidDataException("Optic skeleton does not match mesh");
			}
			Pivot = new Vector3(binaryReader.ReadSingle(), binaryReader.ReadSingle(), binaryReader.ReadSingle());
			if ((Pivot - new Vector3(0f, 0.3253f, 0f)).sqrMagnitude > 1E-06f)
			{
				throw new InvalidDataException("Optic pivot");
			}
			Map = binaryReader.ReadBytes(vertices);
			byte[] map = Map;
			for (int i = 0; i < map.Length; i++)
			{
				if (map[i] >= 13)
				{
					throw new InvalidDataException("Optic joint index");
				}
			}
			idle = new Track(binaryReader);
			hint = new Track(binaryReader);
			if (binaryReader.BaseStream.Position != binaryReader.BaseStream.Length)
			{
				throw new InvalidDataException("Optic clip length");
			}
		}

		internal float RemainingMove()
		{
			float num = idle.Duration * 3f;
			float start = num + hint.Duration + idle.Duration * 5f;
			if (elapsed < 3.92f - hint.Duration)
			{
				return 3.92f - hint.Duration - elapsed;
			}
			return Mathf.Max(segment(num), segment(start));
			float segment(float num2)
			{
				if (elapsed < num2 - 2.2f || elapsed >= num2 + 3.92f)
				{
					return 0f;
				}
				if (elapsed < num2 - 0.22f)
				{
					return num2 - 0.22f - elapsed;
				}
				if (elapsed < num2)
				{
					return 0f;
				}
				if (elapsed < num2 + hint.Duration)
				{
					return num2 + hint.Duration - elapsed;
				}
				return num2 + 3.92f - elapsed;
			}
		}

		internal void ContinueIdle()
		{
			float num = idle.Duration * 3f + hint.Duration;
			float t = ((elapsed >= num) ? (elapsed - num) : elapsed);
			elapsed = num + 2f * idle.Duration + Mathf.Repeat(t, idle.Duration);
		}

		internal void Advance(float seconds)
		{
			float num = idle.Duration * 3f;
			float num2 = num + hint.Duration;
			float num3 = idle.Duration * 5f;
			elapsed = Mathf.Repeat(elapsed + seconds, num2 + num3 + hint.Duration);
			float num4 = ((elapsed >= num2) ? (elapsed - num2) : elapsed);
			float firstBeat = num2 + num3;
			float sweep = Window(num) + 0.64f * Window(firstBeat);
			if (elapsed < 2.6f)
			{
				sweep = 0.64f * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.27f, 3.92f, elapsed + hint.Duration)));
			}
			Sweep = sweep;
			float num5 = ((elapsed >= num2) ? num3 : num);
			Track track = ((num4 >= num5) ? hint : idle);
			num4 = ((num4 >= num5) ? (num4 - num5) : Mathf.Repeat(num4, idle.Duration));
			HintWeight = ((track == hint) ? Mathf.SmoothStep(0f, 1f, Mathf.Min(num4, track.Duration - num4) / 0.12f) : 0f);
			float num6 = Mathf.Min(num4, track.Duration - num4);
			if (num6 < 0.088f)
			{
				float num7 = num6 / 0.088f;
				num6 = num6 * num7 * (2f - num7);
				num4 = ((num4 < 0.088f) ? num6 : (track.Duration - num6));
			}
			float num8 = num4 * (float)(track.Frames - 1) / track.Duration;
			int num9 = Mathf.Clamp((int)num8, 0, track.Frames - 2);
			float t = Mathf.Clamp01(num8 - (float)num9);
			for (int i = 0; i < 13; i++)
			{
				int num10 = num9 * 13 + i;
				Shift[i] = Vector3.LerpUnclamped(track.Position[num10], track.Position[num10 + 13], t);
				Turn[i] = Quaternion.SlerpUnclamped(track.Rotation[num10], track.Rotation[num10 + 13], t);
			}
			Shift[0] -= idle.Position[0];
			Turn[0] = Turn[0] * Quaternion.Inverse(idle.Rotation[0]);
			float Window(float num11)
			{
				return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(num11 - 2.2f, num11 - 0.22f, elapsed)) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(num11 + 1.27f, num11 + 3.92f, elapsed)));
			}
		}
	}

	private sealed class MapPost
	{
		internal Vector3 Focus;

		internal Transform Shadow;

		internal readonly Transform[] Contacts = new Transform[2];

		internal object LightSubject;

		internal bool KeyBound;

		internal bool LampBound;

		internal void Release()
		{
			LightSubject = null;
			if ((bool)Shadow)
			{
				Shadow.gameObject.SetActive(value: false);
				UnityEngine.Object.Destroy(Shadow.gameObject);
			}
		}
	}

	private sealed class AntLeg
	{
		internal int[] Indices;

		internal Vector3 Pivot;

		internal float Sign;
	}

	private sealed class DockLightState
	{
		internal Vector4 Key;

		internal Color Clear;

		internal readonly List<Renderer> Hidden = new List<Renderer>(10);

		internal readonly Dictionary<Material, Vector4> Receivers = new Dictionary<Material, Vector4>();

		internal readonly Dictionary<Material, Vector4> Dust = new Dictionary<Material, Vector4>();

		internal void Hide(Renderer r)
		{
			if (!(r == null) && r.enabled)
			{
				Hidden.Add(r);
				r.enabled = false;
			}
		}
	}

	private sealed class HangingPanel
	{
		internal Transform Anchor;

		internal Transform Hem;

		internal Quaternion Unconstrained;

		internal bool Adjusted;
	}

	private struct RestJoint
	{
		internal Vector3 Position;

		internal Vector3 Scale;

		internal Quaternion Turn;

		internal void Store(Transform joint)
		{
			Position = joint.localPosition;
			Turn = joint.localRotation;
			Scale = joint.localScale;
		}

		internal void Restore(Transform j)
		{
			j.SetLocalPositionAndRotation(Position, Turn);
			j.localScale = Scale;
		}

		internal void Blend(Transform j, float amount)
		{
			Vector3 localScale = j.localScale;
			float t = ((localScale.sqrMagnitude < 0.002f != Scale.sqrMagnitude < 0.002f) ? ((float)((amount > 0.5f) ? 1 : 0)) : amount);
			j.SetLocalPositionAndRotation(Vector3.LerpUnclamped(Position, j.localPosition, t), Quaternion.SlerpUnclamped(Turn, j.localRotation, t));
			j.localScale = Vector3.LerpUnclamped(Scale, localScale, t);
		}
	}

	private sealed class FaceTake : IDisposable
	{
		internal const float Intro = 1.08f;

		internal const float Outro = 0.95f;

		internal float Clock;

		internal readonly SpawnedDollActor Actor;

		internal readonly FaceTrack Track;

		internal readonly Transform Frame;

		internal readonly FaceMedia Media;

		internal readonly FaceEffects Effects;

		internal readonly float InitialZoom;

		internal float Weight;

		internal float Flight;

		private Passage _edge;

		private readonly BridgeSceneStage _stage;

		private readonly Transform[] _joints;

		private readonly RestJoint[] _base;

		private readonly bool[] _world;

		private readonly float[] _face;

		private readonly AccessoryFit _fittings;

		private readonly int[] _shape;

		private bool _applied;

		private readonly float _initialClip;

		private readonly Vector3 _pivot;

		private readonly ResidentOutfit _wardrobe;

		// The handoff was authored on an unarmed resident. Keep only an
		// accessory which the native pose already puts in a hand. The arm
		// remains on its approved track; the grip follows that arm.
		private sealed class CarriedProp
		{
			private readonly Transform joint,hand;
			private readonly bool[] local;
			private Vector3 offset;
			private Quaternion turn;
			internal bool Owns(int i)=>local[i];

			private CarriedProp(Transform root,Transform wrist,Transform[] bones)
			{
				joint=root;hand=wrist;local=new bool[bones.Length];
				for(int i=0;i<bones.Length;i++)
					local[i]=bones[i]==root || bones[i].IsChildOf(root);
			}

			internal static CarriedProp Find(Transform[] joints,string[] names,
				System.Collections.Generic.ICollection<string> allowed,Transform frame)
			{
				if(allowed==null || allowed.Count==0)return null;
				var members=new System.Collections.Generic.HashSet<Transform>();
				for(int i=0;i<names.Length;i++)
					if(allowed.Contains(names[i]))members.Add(joints[i]);
				int left=Array.IndexOf(names,"Wrist_L"),right=Array.IndexOf(names,"Wrist_R");
				int head=Array.IndexOf(names,"Head_M");
				if(left<0 || right<0 || head<0)return null;
				float radius=.14f*frame.TransformVector(Vector3.right).magnitude;
				CarriedProp found=null;
				foreach(var node in members){
					// Exclude face accessories, unweighted scene roots and
					// anything which could move an arm rather than a prop.
					if(members.Contains(node.parent) || node.IsChildOf(joints[head]) ||
					joints[left].IsChildOf(node) || joints[right].IsChildOf(node) ||
					joints[head].IsChildOf(node) || node.localScale.sqrMagnitude<.002f)continue;
					float a=(node.position-joints[left].position).magnitude;
					float b=(node.position-joints[right].position).magnitude;
					if(Mathf.Min(a,b)>radius || Mathf.Max(a,b)<=radius)continue;
					if(found!=null)return null;
					found=new CarriedProp(node,joints[a<b?left:right],joints);
				}
				return found;
			}

			internal void Store()
			{
				offset=hand.InverseTransformPoint(joint.position);
				turn=Quaternion.Inverse(hand.rotation)*joint.rotation;
			}

			internal void Apply(float amount)
			{
				joint.SetPositionAndRotation(hand.TransformPoint(offset),hand.rotation*turn);
				// The native scale was freshly sampled before this handoff.
				// Do not accumulate scale changes or modify the live outfit.
				joint.localScale*=Mathf.Clamp01(amount);
			}
		}
		private readonly System.Collections.Generic.ICollection<string> _propJoints;
		private CarriedProp _carry;
		private bool _gripResolved;
		private IDisposable _performance;
		private Action<float> _samplePerformance;
		private ContactFit _contactFit;

		// This optional wardrobe extension owns just this take. Older
		// wardrobe versions and costumes without a prop keep their pose.
		private System.Collections.Generic.ICollection<string> BindPerformance(SpawnedDollActor actor,string model,string directory){
			var pack=actor.WardrobePack;
			var open=pack?.GetType().GetMethod("OpenPerformanceProps",AllFlags);
			if(open==null)return null;
			try{
				_performance=open.Invoke(pack,new object[]{actor.RigInstance,BridgeLayer,true}) as IDisposable;
				if(_performance==null)return null;
				var type=_performance.GetType();
				var joints=type.GetProperty("PerformanceJoints",AllFlags)?.GetValue(_performance) as System.Collections.Generic.ICollection<string>;
				if(joints==null)throw new InvalidDataException("Missing accessory tracks");
				_samplePerformance=(Action<float>)Delegate.CreateDelegate(typeof(Action<float>),_performance,type.GetMethod("SampleContact",AllFlags));
				if(joints.Contains("Mask01"))_contactFit=ContactFit.For(actor,model,directory);
				return joints;
			}catch(Exception e){
				ReleasePerformance();
				Plugin.Log?.LogWarning("[Contact] Accessory binding skipped for "+model+" "+e.GetBaseException().Message);
				return null;
			}
		}
		private void ReleasePerformance(){
			_samplePerformance=null;
			_contactFit?.Dispose();_contactFit=null;
			_performance?.Dispose();_performance=null;
		}

		private readonly FieldInfo _heldField;

		private readonly Component _layer;

		internal bool Layered => _layer;

		internal float Duration => Track.Info.duration;

		internal FaceTake(BridgeSceneStage stage, SpawnedDollActor actor, FaceTrack track, string directory, float zoom)
		{
			Actor = actor;
			_stage = stage;
			Track = track;
			FaceInfo info = track.Info;
			InitialZoom = zoom;
			Clock = 0f - (track.PassageData?.Lead ?? (1.08f - 0.35f * zoom));
			_joints = new Transform[info.joints.Length];
			_world = new bool[_joints.Length];
			_base = new RestJoint[_joints.Length];
			for (int i = 0; i < _joints.Length; i++)
			{
				if (!actor.JointIndex.TryGetValue(info.joints[i], out var value) || !actor.Joints[value])
				{
					throw new InvalidDataException("Unmatched joint " + info.joints[i]);
				}
				_joints[i] = actor.Joints[value];
			}
			int[] top = info.top;
			foreach (int num in top)
			{
				_world[num] = true;
			}
			Mesh sharedMesh = actor.HeadRenderer.sharedMesh;
			_shape = new int[info.channels.Length];
			_face = new float[_shape.Length];
			for (int k = 0; k < _shape.Length; k++)
			{
				int blendShapeIndex = sharedMesh.GetBlendShapeIndex(info.channels[k]);
				if (blendShapeIndex < 0 || blendShapeIndex >= actor.FaceWeights.Length)
				{
					throw new InvalidDataException("Unmatched face channel " + info.channels[k]);
				}
				_shape[k] = blendShapeIndex;
			}
			Transform obj = actor.RigInstance.GetType().GetProperty("Holder", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(actor.RigInstance) as Transform;
			if (!obj)
			{
				throw new InvalidDataException("Display rig root");
			}
			Camera stageCamera = stage.StageCamera;
			_initialClip = stageCamera.nearClipPlane;
			_pivot = Eyes(actor.Sight);
			Vector3 up = stage.StageRoot.transform.up;
			Quaternion quaternion = Quaternion.LookRotation(Vector3.ProjectOnPlane(stageCamera.transform.position - _pivot, up).normalized, up);
			float magnitude = obj.TransformVector(Vector3.right).magnitude;
			Frame = new GameObject("Bridge.Close." + info.model)
			{
				layer = 28
			}.transform;
			Frame.SetParent(stage.StageRoot.transform, worldPositionStays: false);
			Frame.localScale = Vector3.one * (magnitude / stage.StageRoot.transform.lossyScale.x);
			Frame.SetPositionAndRotation(_pivot - quaternion * (Pos27(info.pivot) * magnitude), quaternion);
			try
			{
				Assembly assembly = actor.RigInstance.GetType().Assembly;
				Type type = assembly.GetType("Gfl2.Destroyer.SignatureHeldModel");
				object obj2 = assembly.GetType("Gfl2.Destroyer.SignatureHeldLayer")?.GetProperty("Supported", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
				_heldField = actor.RigInstance.GetType().GetField("HeldAppearance", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
				bool flag = default(bool);
				int num2;
				if (info.scenes.Length + info.sockets.Length > 0 && type != null && _heldField != null)
				{
					if (obj2 is bool)
					{
						flag = (bool)obj2;
						num2 = 1;
					}
					else
					{
						num2 = 0;
					}
				}
				else
				{
					num2 = 0;
				}
				bool flag2 = ((uint)num2 & (flag ? 1u : 0u)) != 0 && _heldField.GetValue(actor.RigInstance) == null;
				if (flag2)
				{
					Frame.SetParent(actor.Root.transform, worldPositionStays: true);
				}
				_propJoints = BindPerformance(actor, info.model, directory);
				_wardrobe = new ResidentOutfit(_joints, track, directory, _propJoints);
				_fittings = AccessoryFit.Bind(_joints, track, _wardrobe, directory);
				Media = new FaceMedia(Frame, info, directory);
				Effects = new FaceEffects(stage, actor, Frame, info, directory, flag2, _wardrobe);
				if (stage._cinematicLens == null && File.Exists(Path.Combine(directory, "lens.json")))
				{
					stage._cinematicLens = new StudioLens(stage, directory);
				}
				if (flag2)
				{
					_layer = actor.Root.AddComponent(type);
					_heldField.SetValue(actor.RigInstance, _layer);
				}
			}
			catch
			{
				Dispose();
				throw;
			}
		}

		internal void Unapply()
		{
			if (!_applied)
			{
				return;
			}
			_applied = false;
			for (int i = 0; i < _joints.Length; i++)
			{
				if ((bool)_joints[i])
				{
					_base[i].Restore(_joints[i]);
				}
			}
			SkinnedMeshRenderer headRenderer = Actor.HeadRenderer;
			if ((bool)headRenderer)
			{
				for (int j = 0; j < _shape.Length; j++)
				{
					int num = _shape[j];
					headRenderer.SetBlendShapeWeight(num, _face[j]);
					Actor.FaceWeights[num] = _face[j];
				}
			}
		}

		private void Pose(float amount)
		{
			if (amount <= 0f)
			{
				return;
			}
			SkinnedMeshRenderer headRenderer = Actor.HeadRenderer;
			float[] value = Track.Value;
			for (int i = 0; i < _joints.Length; i++)
			{
				_base[i].Store(_joints[i]);
			}
			for (int j = 0; j < _shape.Length; j++)
			{
				_face[j] = headRenderer.GetBlendShapeWeight(_shape[j]);
			}
			_fittings?.Capture();
			_applied = true;
			int num = 0;
			int num2 = 0;
			while (num2 < _joints.Length)
			{
				Transform transform = _joints[num2];
				if (!_world[num2])
				{
					Place27(transform, value, num);
				}
				else
				{
					transform.SetPositionAndRotation(Frame.TransformPoint(Pos27(value, num)), Frame.rotation * Rot27(value, num + 3));
					float magnitude = transform.parent.TransformVector(Vector3.right).magnitude;
					transform.localScale = Pos27(value, num + 7) * (Frame.lossyScale.x / Mathf.Max(1E-05f, magnitude));
				}
				num2++;
				num += 10;
			}
			if (_edge != null)
			{
				if (!_gripResolved)
				{
					_carry = CarriedProp.Find(_joints, Track.Info.joints, _propJoints, Frame);
					_gripResolved = true;
				}
				_carry?.Store();
				for (int k = 0; k < _joints.Length; k++)
				{
					if (_carry == null || !_carry.Owns(k)) _edge.Put(k, _joints[k], _base[k], _world[k], Frame);
				}
				_carry?.Apply(amount);
			}
			else if (Track.PassageData != null)
			{
				Track.PassageData.ReleaseArm(Clock, _joints);
			}
			else if (amount < 1f)
			{
				for (int l = 0; l < _joints.Length; l++)
				{
					_base[l].Blend(_joints[l], amount);
				}
			}
			_wardrobe.Apply(_joints, _base);
			_fittings?.Apply(_base, Clock);
			Actor.Resident?.ShowHeadStyle();
			for (int m = 0; m < _shape.Length; m++)
			{
				int num3 = _shape[m];
				float t = _edge?.Face(Track.Info.channels[m]) ?? amount;
				float num4 = Mathf.LerpUnclamped(_face[m], value[num + m], t);
				headRenderer.SetBlendShapeWeight(num3, num4);
				Actor.FaceWeights[num3] = num4;
			}
		}

		internal bool Tick(float delta)
		{
			Camera stageCamera = _stage.StageCamera;
			Clock += delta;
			Passage passageData = Track.PassageData;
			if (Clock >= Duration + (passageData?.Tail ?? 0.95f))
			{
				return false;
			}
			float clock = Clock;
			Track.Sample(clock);
			if (passageData != null)
			{
				_edge = (passageData.Sample(clock, Duration) ? passageData : null);
				Flight = _edge?.Flight ?? 1f;
				Weight = _edge?.Body ?? 1f;
			}
			else
			{
				float num = 1.08f - 0.35f * InitialZoom;
				Flight = EaseSelection((clock + num) / (0.74f * num)) * (1f - EaseSelection((clock - Duration - 0.27f) / 0.67999995f));
				Weight = EaseSelection((clock + num * 0.57f) / (num * 0.48f)) * (1f - EaseSelection((clock - Duration) / 0.513f));
			}
			Pose(Weight);
			_samplePerformance?.Invoke(clock);
			float[] value = Track.Value;
			int lens = Track.Lens;
			Vector3 destination = Frame.TransformPoint(Pos27(value, lens));
			Quaternion to = Frame.rotation * Rot27(value, lens + 3);
			float num2 = Mathf.Max(1f, 1.48f / stageCamera.aspect);
			float fov = 2f * Mathf.Atan(12f * num2 / Mathf.Max(10f, value[lens + 7])) * 57.29578f;
			if (clock < 0f && InitialZoom > 0f)
			{
				_stage.FrameFace(InitialZoom, Actor.Sight);
			}
			stageCamera.nearClipPlane = Mathf.Lerp(_initialClip, 0.014f, Flight);
			BlendLens(stageCamera, _pivot, stageCamera.transform.position, stageCamera.transform.rotation, stageCamera.fieldOfView, destination, to, fov, Flight);
			Media.Step(clock);
			Effects.Step(clock);
			if (_stage._cinematicLens != null)
			{
				_stage._cinematicLens.Step(Track.Info.model, clock);
			}
			return true;
		}

		public void Dispose()
		{
			try
			{
				Unapply();
			}
			finally
			{
				if ((bool)_stage && (bool)_stage.StageCamera)
				{
					_stage.StageCamera.nearClipPlane = _initialClip;
				}
				if ((bool)_layer)
				{
					if (Actor.RigInstance != null && ReferenceEquals(_heldField.GetValue(Actor.RigInstance), _layer))
					{
						_heldField.SetValue(Actor.RigInstance, null);
					}
					UnityEngine.Object.Destroy(_layer);
				}
				_stage._cinematicLens?.Clear();
				ReleasePerformance();
				Effects?.Dispose();
				Media?.Dispose();
				if ((bool)Frame)
				{
					Frame.gameObject.SetActive(value: false);
					UnityEngine.Object.Destroy(Frame.gameObject);
				}
			}
		}
	}

	private sealed class FaceCoverage : IDisposable
	{
		private const CameraEvent BeforeEye = CameraEvent.BeforeForwardOpaque;

		private static readonly int ReceiverId = Shader.PropertyToID("_SourceBridgeFace");

		private static readonly int ResponseId = Shader.PropertyToID("_OnHitColor");

		private static readonly int SizeId = Shader.PropertyToID("_TutorialColor");

		private readonly Camera _camera;

		private readonly SpawnedDollActor _actor;

		private readonly Shader _mask;

		private readonly Shader _alpha;

		private readonly Shader _add;

		private readonly Shader _flush;

		private readonly bool _skin;

		private readonly List<Material> _draw = new List<Material>();

		private readonly List<Material> _pigments = new List<Material>();

		private readonly EffectCue[] _gates;

		private CommandBuffer _pass;

		private RenderTexture _coverage;

		private int _width;

		private int _height;

		private bool _on;

		internal static int Kind(string bone)
		{
			switch (bone)
			{
			case "Face_Eye_L":
			case "Face_Eye_R":
				return 1;
			case "Head_M":
				return 2;
			default:
				return 0;
			}
		}

		internal static FaceCoverage Open(FaceLibrary library, Camera camera, SpawnedDollActor actor, FaceInfo info, string directory)
		{
			if (!camera || !actor.HeadRenderer || !Array.Exists(info.sockets, (EffectCue c) => Kind(c.bone) != 0))
			{
				return null;
			}
			try
			{
				return new FaceCoverage(library.Light(directory), camera, actor, info);
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("[Contact] Receiver unavailable: " + ex.GetBaseException().Message);
				return null;
			}
		}

		private FaceCoverage(AssetBundle library, Camera camera, SpawnedDollActor actor, FaceInfo info)
		{
			_camera = camera;
			_actor = actor;
			_mask = Require("facemask");
			_alpha = Require("irisover");
			_add = Require("irisadd");
			_flush = Require("flush");
			_skin = Array.Exists(info.sockets, (EffectCue c) => Kind(c.bone) == 2);
			_gates = Array.FindAll(info.sockets, (EffectCue c) => Kind(c.bone) != 0);
			Shader Require(string id)
			{
				Shader shader = library.LoadAsset<Shader>("assets/bridge/" + id + ".shader");
				if (!shader || !shader.isSupported)
				{
					throw new InvalidDataException("Missing receiver " + id);
				}
				return shader;
			}
		}

		private static Vector3 Response(int kind, string name)
		{
			if (kind == 2)
			{
				return new Vector3(3f, 0.069f, 0f);
			}
			switch (name)
			{
			case "glow_2116":
			case "glow_9056":
			case "glow_9055":
			case "wb_ramp_417":
			case "glow010_201":
			case "wb_glow_441":
			case "wb_glow_447":
			case "wb_mask_429":
			case "glow_eye_7000":
			case "glow_add_7001":
			case "glow_add_7022":
			case "wb_lewis_eye_401":
			case "glow_blend_7002":
			case "glow_9102_as03":
			case "glow_9102_as01":
			case "glow_9102_as02":
			case "glow_9101_td":
			case "glow_9102_td":
			case "glow_9100_td":
				return new Vector3(2f, 0.28f, 0f);
			case "heart_003":
			case "wb_heart_414":
				return new Vector3(1.35f, 0.39f, 0f);
			case "ring_6007":
			case "saoguang_9003":
			case "eye_glow_ha_7001":
			case "wb_saoguang_438":
			case "yuan_mo_7000":
				return new Vector3(1f, 0.4f, 0f);
			case "glow_9057":
			case "glow_9061":
			case "glow_9062":
			case "glow_9102_as05":
			case "glow_9102_as04":
			case "wb_line_7009":
			case "WB_Turbulence_879":
				return new Vector3(1f, 0.58f, 0f);
			case "star_9007":
			case "glow_5034":
			case "wb_glow_400":
			case "glow_5011_add":
			case "glow_5010_add":
			case "glow_5010_alpha":
			case "glow010_c_201_203":
			case "star_050":
			case "star_151":
			case "wb_Star423":
				return new Vector3(-1f, 1f, 0f);
			default:
				return new Vector3(0f, 1f, 0f);
			}
		}

		internal static void Project(FaceCoverage projection, int kind, Material m)
		{
			if (!m || kind == 0)
			{
				return;
			}
			Vector3 vector = Response(kind, m.name);
			if (projection == null || (m.shader.name != "GFL2Refit/HeldFxLinearAlpha" && m.shader.name != "GFL2Refit/HeldFxLinearAdd"))
			{
				if (vector.x >= 2f && m.HasProperty("_BaseColor"))
				{
					Vector4 vector2 = m.GetVector("_BaseColor");
					vector2.w *= ((vector.x >= 3f) ? 0.036f : 0.012f);
					m.SetVector("_BaseColor", vector2);
				}
			}
			else
			{
				int renderQueue = m.renderQueue;
				m.shader = ((kind == 2) ? projection._flush : (m.shader.name.EndsWith("Add", StringComparison.Ordinal) ? projection._add : projection._alpha));
				m.renderQueue = renderQueue;
				m.SetVector(ResponseId, vector);
				projection._pigments.Add(m);
			}
		}

		private Material CoverageMaterial(Color mask, Texture tex = null)
		{
			Material material = new Material(_mask)
			{
				hideFlags = HideFlags.HideAndDontSave,
				name = "Bridge.ContactMask"
			};
			material.SetVector("_BaseColor", mask);
			material.SetTexture("_BaseMap", tex ? tex : Texture2D.whiteTexture);
			_draw.Add(material);
			return material;
		}

		private void Prepare(int width, int height)
		{
			Clear();
			_width = width;
			_height = height;
			_coverage = new RenderTexture((width + 1) / 2, (height + 1) / 2, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
			{
				name = "Bridge.FacialCoverage",
				hideFlags = HideFlags.HideAndDontSave,
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp
			};
			if (!_coverage.Create())
			{
				throw new InvalidOperationException("Facial coverage target");
			}
			_pass = new CommandBuffer
			{
				name = "Bridge · visible iris and skin"
			};
			_pass.SetRenderTarget(_coverage);
			_pass.SetViewport(new Rect(0f, 0f, _coverage.width, _coverage.height));
			_pass.ClearRenderTarget(clearDepth: true, clearColor: true, Color.clear);
			Material material = CoverageMaterial(Color.clear);
			Material material2 = CoverageMaterial(Color.green);
			SkinnedMeshRenderer[] slots = _actor.Slots;
			foreach (SkinnedMeshRenderer skinnedMeshRenderer in slots)
			{
				if (!skinnedMeshRenderer || !skinnedMeshRenderer.sharedMesh)
				{
					continue;
				}
				bool flag = skinnedMeshRenderer == _actor.HeadRenderer;
				if (!flag && !_skin)
				{
					continue;
				}
				Material[] sharedMaterials = skinnedMeshRenderer.sharedMaterials;
				for (int j = 0; j < sharedMaterials.Length && j < skinnedMeshRenderer.sharedMesh.subMeshCount; j++)
				{
					Material material3 = sharedMaterials[j];
					if (!material3)
					{
						continue;
					}
					string text = material3.name.ToLowerInvariant();
					if (text.Contains("shadowproxy") || text.Contains("overlay_") || text.Contains("eyenewadd") || text.Contains("eyenewmul"))
					{
						continue;
					}
					Material material4 = material;
					if (flag && text.Contains("eyenew"))
					{
						Texture texture = (material3.HasProperty("_BaseMap") ? material3.GetTexture("_BaseMap") : null);
						if (!texture && material3.HasProperty("_MainTex"))
						{
							texture = material3.GetTexture("_MainTex");
						}
						material4 = CoverageMaterial(Color.red, texture);
					}
					else if (flag && text.Contains("faceuber") && !text.Contains("shetou"))
					{
						material4 = material2;
					}
					else if (flag && !text.Contains("eyelash") && !text.Contains("fringe") && !text.Contains("hairuber"))
					{
						continue;
					}
					_pass.DrawRenderer(skinnedMeshRenderer, material4, j, 0);
				}
			}
			_pass.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
			_pass.SetViewport(new Rect(0f, 0f, width, height));
			foreach (Material pigment in _pigments)
			{
				if ((bool)pigment)
				{
					pigment.SetTexture(ReceiverId, _coverage);
					pigment.SetVector(SizeId, new Vector4(1f / (float)width, 1f / (float)height, 0f, 0f));
				}
			}
		}

		internal void Step(float time)
		{
			bool flag = false;
			if ((bool)_camera && (bool)_camera.targetTexture && _pigments.Count != 0)
			{
				EffectCue[] gates = _gates;
				foreach (EffectCue effectCue in gates)
				{
					if (time >= effectCue.start && time < effectCue.start + effectCue.duration)
					{
						flag = true;
						break;
					}
				}
			}
			if (flag)
			{
				RenderTexture targetTexture = _camera.targetTexture;
				if (!_coverage || !_coverage.IsCreated() || _width != targetTexture.width || _height != targetTexture.height)
				{
					Prepare(targetTexture.width, targetTexture.height);
				}
			}
			if (flag != _on)
			{
				if (flag)
				{
					_camera.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, _pass);
				}
				else if ((bool)_camera)
				{
					_camera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, _pass);
				}
				_on = flag;
			}
		}

		private void Clear()
		{
			if (_on && (bool)_camera)
			{
				_camera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, _pass);
			}
			_on = false;
			_pass?.Release();
			_pass = null;
			if ((bool)_coverage)
			{
				foreach (Material pigment in _pigments)
				{
					if ((bool)pigment)
					{
						pigment.SetTexture(ReceiverId, null);
					}
				}
				_coverage.Release();
				UnityEngine.Object.Destroy(_coverage);
			}
			_coverage = null;
			foreach (Material item in _draw)
			{
				if ((bool)item)
				{
					UnityEngine.Object.Destroy(item);
				}
			}
			_draw.Clear();
		}

		public void Dispose()
		{
			Clear();
			_pigments.Clear();
		}
	}

	private sealed class FaceLibrary : IDisposable
	{
		internal sealed class RenderSlot
		{
			public int[] route;

			public string[] mats;

			public bool custom;

			public string name;
		}

		internal sealed class Template
		{
			public string name;

			public RenderSlot[] surfaces;
		}

		internal readonly Dictionary<string, Template> Prefabs;

		private readonly JObject _surfaces;

		private readonly Type _surface;

		private readonly Type _lease;

		private readonly FieldInfo _textures;

		private readonly MethodInfo _make;

		private readonly AssetBundle _bundle;

		private AssetBundle _light;

		internal FaceLibrary(Assembly assembly, string dir)
		{
			Type type = assembly.GetType("Gfl2.Destroyer.SignatureVisual", throwOnError: true);
			_surface = type.GetNestedType("Surface", BindingFlags.NonPublic);
			_lease = assembly.GetType("Gfl2.Destroyer.SignatureVisualLease", throwOnError: true);
			_textures = _lease.GetField("Textures", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			_make = type.GetMethod("EffectMaterial", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			if (_surface == null || _textures == null || _make == null)
			{
				throw new InvalidDataException("The refit visual library is missing");
			}
			Prefabs = JsonConvert.DeserializeObject<Dictionary<string, Template>>(File.ReadAllText(Path.Combine(dir, "templates.json")));
			_surfaces = JObject.Parse(File.ReadAllText(Path.Combine(dir, "surfaces.json")));
			_bundle = AssetBundle.LoadFromFile(Path.Combine(dir, "contact-stage.bundle"));
			if (!_bundle)
			{
				throw new InvalidDataException("Cannot load native face effects");
			}
		}

		internal T Asset<T>(string tag) where T : UnityEngine.Object
		{
			T val = _bundle.LoadAsset<T>(tag);
			if (!val)
			{
				throw new InvalidDataException("Missing effect asset " + tag);
			}
			return val;
		}

		internal Component Lease(GameObject group, bool layered)
		{
			Component component = group.AddComponent(_lease);
			if (layered)
			{
				_lease.GetField("Held", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).SetValue(component, true);
				_lease.GetField("LinearTarget", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).SetValue(component, true);
			}
			return component;
		}

		internal Material Make(Component lease, string tag)
		{
			if (string.IsNullOrEmpty(tag))
			{
				return null;
			}
			JToken jToken = _surfaces[tag];
			if (jToken == null)
			{
				throw new InvalidDataException("Missing surface " + tag);
			}
			object obj = jToken.ToObject(_surface);
			IDictionary dictionary = (IDictionary)_textures.GetValue(lease);
			foreach (JProperty item in jToken["maps"].Children<JProperty>())
			{
				string text = (string)item.Value;
				if (!dictionary.Contains(text))
				{
					dictionary.Add(text, Asset<Texture2D>(text));
				}
			}
			try
			{
				Material material = (Material)_make.Invoke(null, new object[3]
				{
					obj,
					lease,
					(bool)jToken["custom"]
				});
				if (!material || !material.shader || !material.shader.isSupported)
				{
					throw new InvalidDataException("Refit effect shader unavailable " + tag);
				}
				return material;
			}
			finally
			{
				dictionary.Clear();
			}
		}

		internal AssetBundle Light(string directory)
		{
			if (!_light)
			{
				_light = AssetBundle.LoadFromFile(Path.Combine(directory, "contact-light.bundle"));
			}
			if (!_light)
			{
				throw new InvalidDataException("Missing contact-light");
			}
			return _light;
		}

		public void Dispose()
		{
			if ((bool)_bundle)
			{
				_bundle.Unload(unloadAllLoadedObjects: true);
			}
			if ((bool)_light)
			{
				_light.Unload(unloadAllLoadedObjects: true);
			}
		}
	}

	private sealed class FaceEffects : IDisposable
	{
		private sealed class Gate
		{
			internal Transform Root;

			internal float Begin;

			internal float End;

			internal ParticleSystem[] Emitters;

			internal bool Shown;

			internal bool Ever;

			internal void Set(float clock)
			{
				bool flag = clock >= Begin && clock < End;
				if (!Root || flag == Shown)
				{
					return;
				}
				Shown = flag;
				Root.gameObject.SetActive(flag);
				if (!flag)
				{
					return;
				}
				Ever = true;
				ParticleSystem[] emitters = Emitters;
				foreach (ParticleSystem particleSystem in emitters)
				{
					if ((bool)particleSystem && particleSystem.gameObject.activeInHierarchy && !particleSystem.name.StartsWith("SubEmitter", StringComparison.OrdinalIgnoreCase))
					{
						particleSystem.Play(withChildren: false);
						if (clock - Begin > 0.04f)
						{
							particleSystem.Simulate(Mathf.Min(clock - Begin, End - Begin), withChildren: false, restart: true, fixedTimeStep: false);
						}
						if (!particleSystem.isPlaying)
						{
							particleSystem.Play(withChildren: false);
						}
					}
				}
			}
		}

		private sealed class Animated
		{
			internal AnimationClip Curve;

			internal Vector3 Offset;

			internal Quaternion Facing = Quaternion.identity;

			private ParticleSystemRenderer[] _ribbons;

			private MaterialPropertyBlock _stream;

			internal Transform Target;

			internal void BindMist(Shader mist)
			{
				if (!mist || !mist.isSupported)
				{
					return;
				}
				_ribbons = Target.GetComponentsInChildren<ParticleSystemRenderer>(includeInactive: true);
				_stream = new MaterialPropertyBlock();
				List<ParticleSystemVertexStream> list = new List<ParticleSystemVertexStream>();
				ParticleSystemRenderer[] ribbons = _ribbons;
				foreach (ParticleSystemRenderer particleSystemRenderer in ribbons)
				{
					particleSystemRenderer.GetActiveVertexStreams(list);
					if (!list.Contains(ParticleSystemVertexStream.UV2))
					{
						int num = list.IndexOf(ParticleSystemVertexStream.UV);
						if (num >= 0)
						{
							list.Insert(num + 1, ParticleSystemVertexStream.UV2);
							particleSystemRenderer.SetActiveVertexStreams(list);
						}
					}
					list.Clear();
					Material sharedMaterial = particleSystemRenderer.sharedMaterial;
					if ((bool)sharedMaterial && !(sharedMaterial.shader == mist) && sharedMaterial.shader.name.StartsWith("GFL2Refit/Held", StringComparison.Ordinal))
					{
						int renderQueue = sharedMaterial.renderQueue;
						sharedMaterial.shader = mist;
						sharedMaterial.renderQueue = renderQueue;
					}
				}
			}

			internal void Sample(float time)
			{
				if (!Target || !Target.gameObject.activeInHierarchy)
				{
					return;
				}
				Curve.SampleAnimation(Target.gameObject, Mathf.Min(time, Curve.length));
				if (Offset != Vector3.zero)
				{
					Target.SetLocalPositionAndRotation(Offset + Facing * Target.localPosition, Facing * Target.localRotation);
				}
				if (_ribbons == null)
				{
					return;
				}
				ParticleSystemRenderer[] ribbons = _ribbons;
				foreach (ParticleSystemRenderer particleSystemRenderer in ribbons)
				{
					if ((bool)particleSystemRenderer)
					{
						particleSystemRenderer.GetPropertyBlock(_stream);
						float x = _stream.GetFloat("_MaskVal");
						_stream.SetVector("_OnHitColor", new Vector4(x, 0.05f, 0.18f, 0f));
						particleSystemRenderer.SetPropertyBlock(_stream);
					}
				}
			}
		}

		private readonly List<Gate> _gates = new List<Gate>();

		private readonly List<Animated> _animated = new List<Animated>();

		private readonly Dictionary<string, Material> _materials = new Dictionary<string, Material>();

		private readonly List<GameObject> _mounted = new List<GameObject>();

		private readonly Dictionary<string, Transform> _world = new Dictionary<string, Transform>();

		private readonly FaceCoverage _receiver;

		internal int Emitters;

		internal int SurfaceCount;

		internal int MissingShaders;

		internal int Gates => _gates.Count;

		internal int Shown
		{
			get
			{
				int num = 0;
				foreach (Gate gate in _gates)
				{
					if (gate.Ever)
					{
						num++;
					}
				}
				return num;
			}
		}

		private static Transform Child(Transform t, int[] route)
		{
			foreach (int index in route)
			{
				t = t.GetChild(index);
			}
			return t;
		}

		internal FaceEffects(BridgeSceneStage stage, SpawnedDollActor actor, Transform group, FaceInfo info, string directory, bool layered, ResidentOutfit outfit)
		{
			if (info.scenes.Length == 0 && info.sockets.Length == 0)
			{
				return;
			}
			FaceLibrary library = stage._faceAssets ?? (stage._faceAssets = new FaceLibrary(actor.RigInstance.GetType().Assembly, directory));
			Component lease = library.Lease(group.gameObject, layered);
			_receiver = (layered ? FaceCoverage.Open(library, stage.StageCamera, actor, info, directory) : null);
			try
			{
				EffectCue[] scenes = info.scenes;
				foreach (EffectCue effectCue in scenes)
				{
					Transform transform = new GameObject("Bridge.Director")
					{
						layer = 28
					}.transform;
					transform.SetParent(group, worldPositionStays: false);
					transform.localScale = Vector3.one * info.factor;
					Transform value = Spawn(effectCue.asset, transform);
					_world.Add(effectCue.asset, value);
				}
				scenes = info.controls;
				foreach (EffectCue effectCue2 in scenes)
				{
					AddGate(Child(_world[effectCue2.asset], effectCue2.route), effectCue2.start, effectCue2.duration, effectCue2.seed);
				}
				scenes = info.curves;
				foreach (EffectCue effectCue3 in scenes)
				{
					Transform transform2 = Child(_world[effectCue3.asset], effectCue3.route);
					AnimationClip animationClip = library.Asset<AnimationClip>(effectCue3.clip);
					if (!animationClip.legacy && !transform2.GetComponent<Animator>())
					{
						transform2.gameObject.AddComponent<Animator>().cullingMode = AnimatorCullingMode.AlwaysAnimate;
					}
					Animated animated = new Animated
					{
						Target = transform2,
						Curve = animationClip
					};
					if (effectCue3.clip == "a1302d8dabf6cd52e0db3")
					{
						animated.Offset = new Vector3(-0.071f, 1.102f, 0.765f);
						animated.Facing = Quaternion.Euler(0f, 195.00032f, 0f);
						_world[effectCue3.asset].localRotation = Quaternion.identity;
					}
					else if (layered && effectCue3.clip == "aeb55463245094735c7a0")
					{
						try
						{
							Shader shader = library.Light(directory).LoadAsset<Shader>("assets/bridge/mist.shader");
							if ((bool)shader && shader.isSupported)
							{
								animated.BindMist(shader);
								_world[effectCue3.asset].localRotation = Quaternion.identity;
							}
						}
						catch (Exception ex)
						{
							Plugin.Log?.LogWarning("[Contact] Lens mist unavailable: " + ex.Message);
						}
					}
					_animated.Add(animated);
				}
				scenes = info.scenes;
				foreach (EffectCue effectCue4 in scenes)
				{
					Transform scene = _world[effectCue4.asset];
					if (!_gates.Exists((Gate c) => c.Root == scene) && effectCue4.active)
					{
						AddGate(scene, 0f, info.duration, 0);
					}
				}
				scenes = info.sockets;
				foreach (EffectCue effectCue5 in scenes)
				{
					if (!outfit.Stowed(effectCue5.bone))
					{
						if (!actor.JointIndex.TryGetValue(effectCue5.bone, out var value2) || !actor.Joints[value2])
						{
							throw new InvalidDataException("Missing effect target " + effectCue5.bone);
						}
						GameObject gameObject = new GameObject("Bridge.Socket." + effectCue5.slot)
						{
							layer = 28
						};
						_mounted.Add(gameObject);
						gameObject.transform.SetParent(actor.Joints[value2], worldPositionStays: false);
						Place27(gameObject.transform, effectCue5.attachment, 0);
						Transform transform3 = Spawn(effectCue5.asset, gameObject.transform, FaceCoverage.Kind(effectCue5.bone));
						transform3.SetLocalPositionAndRotation(Pos27(effectCue5.pos), Quaternion.Euler(Pos27(effectCue5.rot)));
						transform3.localScale = Pos27(effectCue5.scale);
						AddGate(transform3, effectCue5.start, effectCue5.duration, 0);
					}
				}
				_gates.Sort((Gate l, Gate r) => l.Begin.CompareTo(r.Begin));
				void AddGate(Transform root, float begin, float duration, int seed)
				{
					root.gameObject.SetActive(value: false);
					ParticleSystem[] componentsInChildren = root.GetComponentsInChildren<ParticleSystem>(includeInactive: true);
					if (seed > 0)
					{
						for (int j = 0; j < componentsInChildren.Length; j++)
						{
							componentsInChildren[j].useAutoRandomSeed = false;
							componentsInChildren[j].randomSeed = (uint)(seed + j);
						}
					}
					_gates.Add(new Gate
					{
						Root = root,
						Begin = begin,
						End = begin + duration,
						Emitters = componentsInChildren
					});
				}
			}
			catch
			{
				Dispose();
				throw;
			}
			Transform Spawn(string asset, Transform parent, int kind = 0)
			{
				GameObject gameObject2 = UnityEngine.Object.Instantiate(library.Asset<GameObject>(asset), parent, worldPositionStays: false);
				gameObject2.SetActive(value: false);
				FaceLibrary.Template template = library.Prefabs[asset];
				gameObject2.name = template.name;
				SetLayerRecursively(gameObject2.transform, 28);
				FaceLibrary.RenderSlot[] surfaces = template.surfaces;
				foreach (FaceLibrary.RenderSlot renderSlot in surfaces)
				{
					Transform transform4 = Child(gameObject2.transform, renderSlot.route);
					Renderer component = transform4.GetComponent<Renderer>();
					if (transform4.name != renderSlot.name || !component)
					{
						throw new InvalidDataException("FX renderer order " + renderSlot.name);
					}
					Material[] array = new Material[renderSlot.mats.Length];
					for (int k = 0; k < renderSlot.mats.Length; k++)
					{
						string text = renderSlot.mats[k];
						if (!string.IsNullOrEmpty(text))
						{
							string key = ((kind == 0) ? text : (text + "." + kind));
							if (!_materials.TryGetValue(key, out var value3))
							{
								value3 = library.Make(lease, text);
								FaceCoverage.Project(_receiver, kind, value3);
								_materials.Add(key, value3);
							}
							array[k] = value3;
							if (value3.shader.name == "Hidden/InternalErrorShader")
							{
								MissingShaders++;
							}
						}
					}
					component.sharedMaterials = array;
					SurfaceCount++;
				}
				ParticleSystem[] componentsInChildren = gameObject2.GetComponentsInChildren<ParticleSystem>(includeInactive: true);
				for (int j = 0; j < componentsInChildren.Length; j++)
				{
					ParticleSystem.MainModule main = componentsInChildren[j].main;
					main.useUnscaledTime = true;
					main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
					main.stopAction = ParticleSystemStopAction.None;
					Emitters++;
				}
				Light[] componentsInChildren2 = gameObject2.GetComponentsInChildren<Light>(includeInactive: true);
				foreach (Light obj2 in componentsInChildren2)
				{
					obj2.cullingMask = 268435456;
					obj2.shadows = LightShadows.None;
				}
				return gameObject2.transform;
			}
		}

		internal void Step(float t)
		{
			foreach (Gate gate in _gates)
			{
				gate.Set(t);
			}
			_receiver?.Step(t);
			if (t < 0f)
			{
				return;
			}
			foreach (Animated item in _animated)
			{
				item.Sample(t);
			}
			foreach (KeyValuePair<string, Material> material in _materials)
			{
				Material value = material.Value;
				if ((bool)value && value.HasProperty("_InsideHeightBias"))
				{
					value.SetFloat("_InsideHeightBias", t);
				}
			}
		}

		public void Dispose()
		{
			_receiver?.Dispose();
			foreach (GameObject item in _mounted)
			{
				if ((bool)item)
				{
					item.SetActive(value: false);
					UnityEngine.Object.Destroy(item);
				}
			}
			_mounted.Clear();
		}
	}

	private sealed class ContactFit : IDisposable
	{
		private SkinnedMeshRenderer _target;

		private Mesh _before;

		private Mesh _rebound;

		internal static ContactFit For(SpawnedDollActor actor, string model, string directory)
		{
			string path = Path.Combine(directory, "Motions", model + ".fit");
			if (!File.Exists(path))
			{
				return null;
			}
			ContactFit contactFit = new ContactFit();
			try
			{
				contactFit.Install(actor, path);
				return contactFit;
			}
			catch
			{
				contactFit.Dispose();
				throw;
			}
		}

		private static Vector3 V(BinaryReader f)
		{
			return new Vector3(f.ReadSingle(), f.ReadSingle(), f.ReadSingle());
		}

		private void Install(SpawnedDollActor actor, string path)
		{
			using BinaryReader binaryReader = new BinaryReader(File.OpenRead(path));
			if (Encoding.ASCII.GetString(binaryReader.ReadBytes(8)) != "BFIT2701")
			{
				throw new InvalidDataException("Face skin revision");
			}
			int num = binaryReader.ReadInt32();
			int num2 = binaryReader.ReadInt32();
			int num3 = binaryReader.ReadInt32();
			int num4 = binaryReader.ReadInt32();
			if ((uint)num >= 2u || num4 <= 0 || num4 > 128)
			{
				throw new InvalidDataException("Mask palette");
			}
			_target = actor.Slots[num];
			_before = _target.sharedMesh;
			if (num2 < 0 || num3 < 1 || num2 > _before.vertexCount - num3)
			{
				throw new InvalidDataException("Mask vertex range");
			}
			Vector3[] vertices = _before.vertices;
			Vector3[] normals = _before.normals;
			Vector4[] tangents = _before.tangents;
			Transform[] bones = _target.bones;
			Matrix4x4[] bindposes = _before.bindposes;
			BoneWeight[] boneWeights = _before.boneWeights;
			bool[] array = new bool[bindposes.Length];
			for (int i = 0; i < num4; i++)
			{
				string text = Encoding.UTF8.GetString(binaryReader.ReadBytes(binaryReader.ReadUInt16()));
				int num5 = Array.IndexOf(bones, actor.Joints[actor.JointIndex[text]]);
				if ((uint)num5 >= bindposes.Length || array[num5])
				{
					throw new InvalidDataException("Missing accessory bone " + text);
				}
				Matrix4x4 matrix4x = default(Matrix4x4);
				for (int j = 0; j < 4; j++)
				{
					for (int k = 0; k < 4; k++)
					{
						matrix4x[j, k] = binaryReader.ReadSingle();
					}
				}
				bindposes[num5] = matrix4x;
				array[num5] = true;
			}
			for (int l = 0; l < boneWeights.Length; l++)
			{
				BoneWeight boneWeight = boneWeights[l];
				bool flag = l >= num2 && l < num2 + num3;
				if (array[boneWeight.boneIndex0] != flag || (boneWeight.weight1 > 0f && array[boneWeight.boneIndex1] != flag) || (boneWeight.weight2 > 0f && array[boneWeight.boneIndex2] != flag) || (boneWeight.weight3 > 0f && array[boneWeight.boneIndex3] != flag))
				{
					throw new InvalidDataException("Unexpected accessory blend");
				}
			}
			for (int m = num2; m < num2 + num3; m++)
			{
				if ((vertices[m] - V(binaryReader)).sqrMagnitude > 1E-10f)
				{
					throw new InvalidDataException("Accessory order changed");
				}
				vertices[m] = V(binaryReader);
				normals[m] = V(binaryReader);
				Vector3 vector = V(binaryReader);
				tangents[m] = new Vector4(vector.x, vector.y, vector.z, binaryReader.ReadSingle());
			}
			if (binaryReader.BaseStream.Position != binaryReader.BaseStream.Length)
			{
				throw new InvalidDataException("Accessory payload length");
			}
			_rebound = UnityEngine.Object.Instantiate(_before);
			_rebound.name = "Bridge performance local bind";
			_rebound.vertices = vertices;
			_rebound.normals = normals;
			_rebound.tangents = tangents;
			_rebound.bindposes = bindposes;
			_target.sharedMesh = _rebound;
			Plugin.Log.LogInfo("[Contact] Native accessory binds " + actor.ChoiceId + " verified vertices=" + num3);
		}

		public void Dispose()
		{
			if ((bool)_rebound)
			{
				if ((bool)_target && _target.sharedMesh == _rebound)
				{
					_target.sharedMesh = _before;
				}
				UnityEngine.Object.Destroy(_rebound);
				_rebound = null;
			}
		}
	}

	private sealed class StudioLens : IDisposable
	{
		private sealed class Keys
		{
			public float rate;

			public float sensor;

			public float focus;

			public float aperture;

			public float focal;

			public float[] weight;

			public float[] chroma;
		}

		private readonly BridgeSceneStage _stage;

		private readonly Dictionary<string, Keys> _models;

		private readonly string _file;

		private AssetBundle _library;

		private CommandBuffer _command;

		private Material _material;

		private RenderTexture _copy;

		private RenderTexture _target;

		private RenderTexture _depth;

		internal float Amount;

		internal float Spread;

		internal bool Active => _command != null;

		internal StudioLens(BridgeSceneStage stage, string dir)
		{
			_stage = stage;
			_file = Path.Combine(dir, "contact-optics.bundle");
			_models = JsonConvert.DeserializeObject<Dictionary<string, Keys>>(File.ReadAllText(Path.Combine(dir, "lens.json")));
		}

		internal void Step(string model, float time)
		{
			if (!_models.TryGetValue(model, out var value) || time < 0f || time * value.rate >= (float)(value.weight.Length - 1))
			{
				Clear();
				return;
			}
			Camera stageCamera = _stage.StageCamera;
			float num = time * value.rate;
			int num2 = (int)num;
			Amount = Mathf.Clamp01(Mathf.Lerp(value.weight[num2], value.weight[num2 + 1], num - (float)num2));
			Spread = Mathf.Clamp01(Mathf.Lerp(value.chroma[num2], value.chroma[num2 + 1], num - (float)num2));
			if (Amount <= 0.0001f && Spread <= 0.0001f)
			{
				Clear();
				return;
			}
			RenderTexture stageDisplayTexture = _stage.StageDisplayTexture;
			RenderTexture stageRenderTexture = _stage.StageRenderTexture;
			if (!stageDisplayTexture || !stageRenderTexture || !_stage._alphaSealQuadMesh || !stageCamera)
			{
				Clear();
				return;
			}
			if (!_library)
			{
				_library = AssetBundle.LoadFromFile(_file);
				if (!_library)
				{
					throw new InvalidDataException("Close lens assets");
				}
				Shader shader = _library.LoadAsset<Shader>("assets/bridge/faceoptics.shader");
				if (!shader || !shader.isSupported)
				{
					throw new InvalidDataException("Close lens pass");
				}
				_material = new Material(shader)
				{
					name = "Bridge.FaceOptics",
					hideFlags = HideFlags.HideAndDontSave
				};
			}
			if ((bool)_material)
			{
				if (_command != null && (_target != stageDisplayTexture || _depth != stageRenderTexture))
				{
					Detach();
				}
				if (_command == null)
				{
					_target = stageDisplayTexture;
					_depth = stageRenderTexture;
					_copy = new RenderTexture(stageDisplayTexture.descriptor)
					{
						name = "Bridge.Look.OpticalCopy",
						filterMode = FilterMode.Bilinear
					};
					_copy.Create();
					_material.SetTexture(BaseMapId, _copy);
					_material.SetTexture(BumpMapId, stageRenderTexture, RenderTextureSubElement.Depth);
					_command = new CommandBuffer
					{
						name = "Bridge.ProfileOptics"
					};
					_material.SetFloat(ConcealLerpId, 0f);
					_command.Blit(stageDisplayTexture, _copy);
					_command.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.Ortho(-1f, 1f, -1f, 1f, -1f, 1f));
					_command.SetRenderTarget(stageDisplayTexture);
					_command.SetViewport(new Rect(0f, 0f, stageDisplayTexture.width, stageDisplayTexture.height));
					_command.DrawMesh(_stage._alphaSealQuadMesh, Matrix4x4.identity, _material, 0, 0);
					_command.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
					_command.SetViewProjectionMatrices(stageCamera.worldToCameraMatrix, stageCamera.projectionMatrix);
					_command.SetViewport(stageCamera.pixelRect);
					stageCamera.AddCommandBuffer(CameraEvent.AfterEverything, _command);
				}
				float num3 = 1f / stageCamera.farClipPlane;
				float num4 = 1f / stageCamera.nearClipPlane;
				float z = (SystemInfo.usesReversedZBuffer ? (num4 - num3) : (num3 - num4));
				float w = (SystemInfo.usesReversedZBuffer ? num3 : num4);
				float num5 = value.focal * value.focal / (value.aperture * (value.focus * 1000f - value.focal));
				_material.SetVector(FinalTintId, new Vector4(1f / (float)stageDisplayTexture.width, 1f / (float)stageDisplayTexture.height, z, w));
				_material.SetVector(BaseColorId, new Vector4(Spread, Amount, value.focus, 0.5f * (float)stageDisplayTexture.height * num5 / value.sensor));
			}
		}

		private void Detach()
		{
			if (_command != null)
			{
				if ((bool)_stage && (bool)_stage.StageCamera)
				{
					_stage.StageCamera.RemoveCommandBuffer(CameraEvent.AfterEverything, _command);
				}
				_command.Release();
				_command = null;
			}
			if ((bool)_copy)
			{
				_copy.Release();
				UnityEngine.Object.Destroy(_copy);
				_copy = null;
			}
			if ((bool)_material)
			{
				_material.SetTexture(BaseMapId, null);
				_material.SetTexture(BumpMapId, null);
			}
			_target = (_depth = null);
		}

		internal void Clear()
		{
			Amount = (Spread = 0f);
			if (_command != null || (bool)_copy)
			{
				Detach();
			}
		}

		public void Dispose()
		{
			Clear();
			if ((bool)_material)
			{
				UnityEngine.Object.Destroy(_material);
			}
			if ((bool)_library)
			{
				_library.Unload(unloadAllLoadedObjects: true);
			}
		}
	}

	private sealed class FaceMedia : IDisposable
	{
		private readonly FaceCue[] _events;

		private readonly AudioSource[] _voices;

		private readonly bool[] _fired;

		private readonly MethodInfo _release;

		internal int Triggered { get; private set; }

		internal int Audible { get; private set; }

		internal int Expected => _events.Length;

		private static AudioClip Decode(string dir, FaceCue cue)
		{
			if (Path.GetFileName(cue.file) != cue.file)
			{
				throw new InvalidDataException("Invalid audio reference");
			}
			using BinaryReader binaryReader = new BinaryReader(File.OpenRead(Path.Combine(dir, "Audio", cue.file)));
			if (binaryReader.ReadUInt32() != 926040912)
			{
				throw new InvalidDataException("Audio magic");
			}
			int num = binaryReader.ReadInt32();
			int num2 = binaryReader.ReadInt32();
			int num3 = binaryReader.ReadInt32();
			if (num <= 0 || num2 < 8000 || num2 > 96000 || num >= 40 * num2 || num3 < 1 || num3 > 2 || binaryReader.BaseStream.Length != 16 + (long)(num * num3) * 2L)
			{
				throw new InvalidDataException("Bad contact sound");
			}
			byte[] array = binaryReader.ReadBytes(num * num3 * 2);
			float[] array2 = new float[num * num3];
			for (int i = 0; i < array2.Length; i++)
			{
				array2[i] = (float)(short)(array[i * 2] | (array[2 * i + 1] << 8)) / 32768f;
			}
			AudioClip audioClip = AudioClip.Create("Bridge performance " + cue.id, num, num3, num2, stream: false);
			if (!audioClip || !audioClip.SetData(array2, 0))
			{
				if ((bool)audioClip)
				{
					UnityEngine.Object.Destroy(audioClip);
				}
				throw new InvalidDataException("Audio data " + cue.id);
			}
			return audioClip;
		}

		private static Type MusicApi()
		{
			Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
			for (int i = 0; i < assemblies.Length; i++)
			{
				Type type = assemblies[i].GetType("Gfl2.ElmoAudio.ElmoMusicApi", throwOnError: false);
				if (type != null)
				{
					return type;
				}
			}
			return null;
		}

		private static void Signal(MethodInfo callback, AudioSource source)
		{
			if (callback == null || !source)
			{
				return;
			}
			try
			{
				callback.Invoke(null, new object[1] { source });
			}
			catch (Exception ex)
			{
				Plugin.Log.LogWarning("[Contact] Speech bus: " + ex.GetBaseException().Message);
			}
		}

		internal FaceMedia(Transform group, FaceInfo track, string directory)
		{
			_events = track.cues;
			_voices = new AudioSource[_events.Length];
			_fired = new bool[_events.Length];
			Type type = MusicApi();
			MethodInfo callback = type?.GetMethod("RegisterSpeechSource", new Type[1] { typeof(AudioSource) });
			_release = type?.GetMethod("UnregisterSpeechSource", new Type[1] { typeof(AudioSource) });
			try
			{
				GUISounds gUISounds = (Singleton<GUISounds>.Instantiated ? Singleton<GUISounds>.Instance : null);
				AudioMixerGroup audioMixerGroup = ((gUISounds == null) ? null : gUISounds.GetCommonSoundsMixerGroup());
				for (int i = 0; i < _events.Length; i++)
				{
					FaceCue faceCue = _events[i];
					AudioSource audioSource = (_voices[i] = group.gameObject.AddComponent<AudioSource>());
					audioSource.playOnAwake = false;
					audioSource.loop = false;
					audioSource.spatialBlend = 0f;
					audioSource.ignoreListenerPause = true;
					audioSource.priority = (faceCue.voice ? 12 : 42);
					if ((bool)audioMixerGroup)
					{
						audioSource.outputAudioMixerGroup = audioMixerGroup;
					}
					audioSource.clip = Decode(directory, faceCue);
					if (faceCue.voice)
					{
						Signal(callback, audioSource);
					}
				}
			}
			catch
			{
				Dispose();
				throw;
			}
		}

		internal void Step(float t)
		{
			SoundSettingsGroup soundSettingsGroup = ((!Singleton<SettingsManager>.Instantiated) ? null : Singleton<SettingsManager>.Instance?.Sound?.Settings);
			bool flag = soundSettingsGroup != null && (soundSettingsGroup.OverallVolume.Value == 0 || soundSettingsGroup.InterfaceVolume.Value == 0);
			for (int i = 0; i < _events.Length; i++)
			{
				AudioSource audioSource = _voices[i];
				FaceCue faceCue = _events[i];
				if (!audioSource)
				{
					continue;
				}
				audioSource.volume = (flag ? 0f : (faceCue.voice ? 1f : 0.81f));
				if (_fired[i] || t < faceCue.time)
				{
					continue;
				}
				_fired[i] = true;
				Triggered++;
				if (!(t - faceCue.time >= audioSource.clip.length))
				{
					if (t - faceCue.time > 0.026f)
					{
						audioSource.time = Mathf.Min(t - faceCue.time, audioSource.clip.length - 0.002f);
					}
					audioSource.Play();
					if (audioSource.isPlaying)
					{
						Audible++;
					}
				}
			}
		}

		public void Dispose()
		{
			for (int i = 0; i < _voices.Length; i++)
			{
				AudioSource audioSource = _voices[i];
				if ((bool)audioSource)
				{
					if (_events[i].voice)
					{
						Signal(_release, audioSource);
					}
					AudioClip clip = audioSource.clip;
					audioSource.Stop();
					audioSource.clip = null;
					if ((bool)clip)
					{
						UnityEngine.Object.Destroy(clip);
					}
				}
			}
		}
	}

	private sealed class FaceCue
	{
		public int id;

		public bool voice;

		public string file;

		public float time;

		public float seconds;
	}

	private sealed class EffectCue
	{
		public string asset;

		public string bone;

		public string clip;

		public int[] route;

		public int seed;

		public int slot;

		public float start;

		public float duration;

		public float offset;

		public float speed;

		public bool active;

		public float[] pos;

		public float[] rot;

		public float[] scale;

		public float[] attachment;
	}

	private sealed class FaceInfo
	{
		public string model;

		public string suit;

		public string clip;

		public float duration;

		public float start;

		public float rate;

		public float factor;

		public float[] pivot;

		public string[] joints;

		public string[] channels;

		public int[] top;

		public FaceCue[] cues;

		public EffectCue[] scenes;

		public EffectCue[] sockets;

		public EffectCue[] controls;

		public EffectCue[] curves;
	}

	private sealed class FaceTrack
	{
		internal readonly FaceInfo Info;

		internal readonly Passage PassageData;

		internal readonly float[] Value;

		private readonly float[] basis;

		private readonly float[] step;

		private readonly float[] full;

		private readonly ushort[] index;

		private readonly ushort[] wide;

		private readonly ushort[] sparse;

		private readonly int frames;

		private readonly float[] _entryLens;

		internal bool UsesEntryLens => _entryLens != null;

		internal int Lens => Info.joints.Length * 10 + Info.channels.Length + 10;

		private static T[] Data<T>(BinaryReader r, int n, int bytes) where T : struct
		{
			byte[] array = r.ReadBytes(checked(n * bytes));
			if (array.Length != n * bytes)
			{
				throw new EndOfStreamException();
			}
			T[] array2 = new T[n];
			Buffer.BlockCopy(array, 0, array2, 0, array.Length);
			return array2;
		}

		internal FaceTrack(string path, string model, string handoff)
		{
			using (FileStream fileStream = File.OpenRead(path))
			{
				using BinaryReader binaryReader = new BinaryReader(fileStream);
				if (Encoding.ASCII.GetString(binaryReader.ReadBytes(8)) != "BRTCH270")
				{
					throw new InvalidDataException("Bridge performance version");
				}
				int num = binaryReader.ReadInt32();
				if (num < 256 || num > 33554432)
				{
					throw new InvalidDataException("Bridge performance size");
				}
				using DeflateStream input = new DeflateStream(fileStream, CompressionMode.Decompress);
				using BinaryReader binaryReader2 = new BinaryReader(input);
				int num2 = binaryReader2.ReadInt32();
				if (num2 <= 0 || num2 > num || num2 > 262144)
				{
					throw new InvalidDataException("Performance manifest");
				}
				Info = JsonConvert.DeserializeObject<FaceInfo>(Encoding.UTF8.GetString(binaryReader2.ReadBytes(num2)));
				if (Info == null || Info.model != model || Info.joints.Length == 0 || Info.channels == null || !(Info.duration > 0f) || !(Info.duration < 40f) || !(Info.start <= 0f) || !(Info.rate > 0f))
				{
					throw new InvalidDataException("Performance binding");
				}
				frames = binaryReader2.ReadInt32();
				int num3 = binaryReader2.ReadInt32();
				int num4 = binaryReader2.ReadInt32();
				int num5 = binaryReader2.ReadInt32();
				if (frames < 2 || frames > 4096 || num3 != Lens + 8 || num3 > 32768 || num4 < 0 || num5 < 0 || num4 > num3 || num5 > num3 || num4 + num5 > num3 || 20L + (long)num2 + (long)num3 * 4L + (long)num4 * 6L + (long)num5 * 2L + (2L * (long)num4 + 4L * (long)num5) * frames != num)
				{
					throw new InvalidDataException("Performance dimensions");
				}
				Value = new float[num3];
				basis = Data<float>(binaryReader2, num3, 4);
				index = Data<ushort>(binaryReader2, num4, 2);
				step = Data<float>(binaryReader2, num4, 4);
				wide = Data<ushort>(binaryReader2, num5, 2);
				sparse = Data<ushort>(binaryReader2, num4 * frames, 2);
				full = Data<float>(binaryReader2, num5 * frames, 4);
				bool[] array = new bool[num3];
				ushort[] array2 = index;
				foreach (int num6 in array2)
				{
					if (num6 >= num3 || array[num6])
					{
						throw new InvalidDataException("Track index");
					}
					array[num6] = true;
				}
				array2 = wide;
				foreach (int num7 in array2)
				{
					if (num7 >= num3 || array[num7])
					{
						throw new InvalidDataException("Large track index");
					}
					array[num7] = true;
				}
			}
			PassageData = Passage.Open(handoff, Info);
			if (PassageData == null || !(Info.start < 0f))
			{
				return;
			}
			Sample(Info.start);
			Vector3 vector = Pos27(Value, Lens);
			Sample(0f);
			Vector3 vector2 = Pos27(Value, Lens);
			if ((vector - vector2).sqrMagnitude > 0.010000001f)
			{
				float[] array3 = new float[8];
				Array.Copy(Value, Lens, array3, 0, array3.Length);
				bool flag = true;
				for (int j = 1; j <= 3 && flag; j++)
				{
					Sample((float)j / Info.rate);
					flag = (Pos27(Value, Lens) - vector2).sqrMagnitude < 3.9999996E-08f && Mathf.Abs(Quaternion.Dot(Rot27(array3, 3), Rot27(Value, Lens + 3))) > 0.9999998f && Mathf.Abs(Value[Lens + 7] - array3[7]) < 0.0002f;
				}
				if (flag)
				{
					_entryLens = array3;
				}
			}
			Array.Clear(Value, 0, Value.Length);
		}

		internal void Sample(float time)
		{
			float num = Mathf.Clamp((time - Info.start) * Info.rate, 0f, frames - 1);
			int num2 = Math.Min(frames - 2, (int)num);
			float num3 = num - (float)num2;
			Array.Copy(basis, Value, basis.Length);
			int num4 = 0;
			int num5 = num2;
			while (num4 < index.Length)
			{
				Value[index[num4]] += step[num4] * ((float)(int)sparse[num5] + (float)(sparse[num5 + 1] - sparse[num5]) * num3);
				num4++;
				num5 += frames;
			}
			int num6 = 0;
			int num7 = num2;
			while (num6 < wide.Length)
			{
				float num8 = full[num7];
				float num9 = full[num7 + 1];
				Value[wide[num6]] = ((Mathf.Abs(num9 - num8) > 3.5f) ? ((num3 < 0.5f) ? num8 : num9) : (num8 + num3 * (num9 - num8)));
				num6++;
				num7 += frames;
			}
			if (time < 0f && _entryLens != null)
			{
				Array.Copy(_entryLens, 0, Value, Lens, 8);
			}
		}
	}

	private sealed class AdjutantGaze
	{
		internal Transform Root;

		internal Transform Neck;

		internal Transform Head;

		internal Transform Left;

		internal Transform Right;

		internal Transform LeftIris;

		internal Transform RightIris;

		internal Vector3 LeftPosition;

		internal Vector3 RightPosition;

		internal float LeftRadius;

		internal float RightRadius;

		internal IKSolverLookAt Solver;

		internal Quaternion NeckPose;

		internal Quaternion HeadPose;

		internal Quaternion LeftPose;

		internal Quaternion RightPose;

		internal bool Applied;

		internal bool Failed;

		internal Vector3 HeadAxis;

		internal Vector3 LeftAxis;

		internal Vector3 RightAxis;

		internal Vector3 NeckAxis;

		internal Quaternion LeftTipPose;

		internal Quaternion RightTipPose;

		internal LensPair Pair;

		internal Vector3 Weights = new Vector3(.5f, .5f, 1f);

		internal StrandGuide[] Guides;

		internal Transform LeftArm, RightArm;
	}

	private struct IrisRest
	{
		internal Vector3 Origin;

		internal Vector3 Center;

		internal Quaternion Orientation;

		internal Quaternion Socket;

		internal Vector3 Axis;

		internal float Size;
	}

	private sealed class LensPair
	{
		internal IrisRest Left;

		internal IrisRest Right;

		internal Quaternion Basis;

		internal Vector3 Center;
	}

	private sealed class ProjectionMesh
	{
		private readonly List<Vector3> verts = new List<Vector3>(2048);

		private readonly List<Vector2> uv = new List<Vector2>(2048);

		private readonly List<int> indices = new List<int>(3072);

		private readonly Mesh mesh;

		private readonly MeshRenderer renderer;

		private float pixel;

		private float gain;

		private Vector2 mid;

		internal ProjectionMesh(BridgeSceneStage stage, string name, Texture2D ramp, bool additive)
		{
			mesh = new Mesh
			{
				name = "Bridge." + name
			};
			mesh.MarkDynamic();
			stage._meshes.Add(mesh);
			Material mat = stage.AntMaterial(name, ramp, Vector3.one, 1f, additive, additive ? 3042 : 3041);
			Transform transform = AntMeshNode("Dinergate." + name, stage.StageCamera.transform, mesh, mat);
			renderer = transform.GetComponent<MeshRenderer>();
			renderer.enabled = false;
		}

		internal void Hide()
		{
			if (renderer != null)
			{
				renderer.enabled = false;
			}
		}

		internal void Begin(Vector2 size, float tan, float amount)
		{
			verts.Clear();
			uv.Clear();
			indices.Clear();
			pixel = 2f * tan / size.y;
			mid = size * 0.5f;
			gain = amount;
		}

		internal void End()
		{
			mesh.Clear(keepVertexLayout: false);
			mesh.SetVertices(verts);
			mesh.SetUVs(0, uv);
			mesh.SetTriangles(indices, 0, calculateBounds: true);
			renderer.enabled = verts.Count != 0;
		}

		private void V(Vector2 p, float z, float tint, float alpha)
		{
			Vector2 vector = (p - mid) * (pixel * z);
			Add(new Vector3(vector.x, vector.y, z), tint, alpha);
		}

		private void Add(Vector3 p, float tint, float alpha)
		{
			verts.Add(p);
			uv.Add(new Vector2(tint, (0.5f + 63f * Mathf.Clamp01(alpha * gain)) / 64f));
		}

		internal Vector3 Lift(Vector2 p, float z)
		{
			Vector2 vector = (p - mid) * (pixel * z);
			return new Vector3(vector.x, vector.y, z);
		}

		internal Vector2 Project(Vector3 p)
		{
			return mid + new Vector2(p.x, p.y) / (pixel * p.z);
		}

		internal void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t0, float t1, float f0, float f1, float start, float end)
		{
			int count = verts.Count;
			Add(a, t0, f0 * start);
			Add(b, t0, f1 * start);
			Add(c, t1, f0 * end);
			Add(d, t1, f1 * end);
			indices.Add(count);
			indices.Add(count + 2);
			indices.Add(count + 1);
			indices.Add(count + 1);
			indices.Add(count + 2);
			indices.Add(count + 3);
		}

		internal void Slice(Vector3 origin, Vector3[] end, float t, float hue, float energy, int steps = 12)
		{
			for (int i = 0; i <= steps; i++)
			{
				float num = (float)i / (float)steps;
				Vector3 a = Vector3.Lerp(end[0], end[3], num);
				Vector3 b = Vector3.Lerp(end[1], end[2], num);
				float num2 = 4f * num * (1f - num);
				for (int j = 0; j <= steps; j++)
				{
					float num3 = (float)j / (float)steps;
					float num4 = 4f * num3 * (1f - num3);
					int count = verts.Count;
					float num5 = Mathf.Min(1f, num4 * 3.16f) * Mathf.Min(1f, num2 * 3.16f);
					Add(Vector3.Lerp(origin, Vector3.Lerp(a, b, num3), t), hue, energy * num5 * (1.04f - 0.12f * num4 * num2));
					if (j != 0 && i != 0)
					{
						int num6 = count - steps - 2;
						indices.Add(num6);
						indices.Add(count - 1);
						indices.Add(count);
						indices.Add(num6);
						indices.Add(count);
						indices.Add(num6 + 1);
					}
				}
			}
		}

		internal void Stroke(Vector3 a, Vector3 b, float w0, float w1, float t0, float t1, float a0, float a1)
		{
			Ray(Project(a), Project(b), a.z, b.z, w0, w1, t0, t1, a0, a1);
		}

		internal void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float z0, float z1, float t0, float t1, float aa, float ab, float ac, float ad)
		{
			int count = verts.Count;
			V(a, z0, t0, aa);
			V(b, z0, t0, ab);
			V(c, z1, t1, ac);
			V(d, z1, t1, ad);
			indices.Add(count);
			indices.Add(count + 2);
			indices.Add(count + 1);
			indices.Add(count + 1);
			indices.Add(count + 2);
			indices.Add(count + 3);
		}

		internal void Ray(Vector2 a, Vector2 b, float z0, float z1, float w0, float w1, float t0, float t1, float f0, float f1)
		{
			Vector2 vector = b - a;
			if (!(vector.sqrMagnitude < 0.001f))
			{
				Vector2 normalized = new Vector2(0f - vector.y, vector.x).normalized;
				Vector2 vector2 = normalized * w0;
				Vector2 vector3 = normalized * w1;
				Quad(a - vector2, a, b - vector3, b, z0, z1, t0, t1, 0f, f0, 0f, f1);
				Quad(a, a + vector2, b, b + vector3, z0, z1, t0, t1, f0, 0f, f1, 0f);
			}
		}

		internal void Glow(Vector2 center, float z, float radius, float tone, float energy)
		{
			Vector2 vector = Vector2.right * radius;
			for (int i = 1; i <= 20; i++)
			{
				float f = (float)i * MathF.PI * 0.1f;
				Vector2 vector2 = new Vector2(Mathf.Cos(f), Mathf.Sin(f)) * radius;
				Quad(center, center, center + vector, center + vector2, z, z, tone, tone, energy, energy, 0f, 0f);
				vector = vector2;
			}
		}
	}

	private sealed class Passage
	{
		private sealed class Header
		{
			public string model;

			public string cue;

			public string[] bones;

			public float lead;

			public float tail;

			public float rate;

			public int inside;

			public int outside;

			public int armFrames;

			public float armStart;

			public int[] arm;
		}

		private readonly Header h;

		private readonly int width;

		private readonly float[] posture;

		private readonly float[] animation;

		private readonly float[] current;

		private readonly float[] nativeArm;

		internal string Binding { get; private set; }

		internal float Lead => h.lead;

		internal float Tail => h.tail;

		internal float Body => current[0];

		internal float Flight => current[1];

		internal bool Authored(int index)
		{
			return Array.BinarySearch(h.arm, index) >= 0;
		}

		internal void ReleaseArm(float t, Transform[] joints)
		{
			int num = h.arm.Length;
			float num2 = Mathf.Clamp((t - h.armStart) * h.rate, 0f, h.armFrames - 1);
			int num3 = Math.Min((int)num2, h.armFrames - 2);
			float t2 = num2 - (float)num3;
			for (int i = 0; i < num; i++)
			{
				int num4 = (num * num3 + i) * 10;
				int num5 = num4 + num * 10;
				Transform obj = joints[h.arm[i]];
				obj.SetLocalPositionAndRotation(Vector3.LerpUnclamped(Pos27(nativeArm, num4), Pos27(nativeArm, num5), t2), Quaternion.SlerpUnclamped(Rot27(nativeArm, num4 + 3), Rot27(nativeArm, num5 + 3), t2));
				obj.localScale = Vector3.LerpUnclamped(Pos27(nativeArm, num4 + 7), Pos27(nativeArm, num5 + 7), t2);
			}
		}

		internal float Face(string key)
		{
			if (key.StartsWith("Eyes_", StringComparison.Ordinal))
			{
				return current[3];
			}
			if (key.StartsWith("Brow_", StringComparison.Ordinal))
			{
				return current[4];
			}
			if (key.StartsWith("Mouth_", StringComparison.Ordinal))
			{
				return current[5];
			}
			return current[2];
		}

		internal static Passage Open(string path, FaceInfo info)
		{
			if (!File.Exists(path))
			{
				return null;
			}
			try
			{
				return new Passage(path, info);
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("[Contact] Standalone handoff skipped " + info.model + " " + ex.Message);
				return null;
			}
		}

		private static float[] Read(BinaryReader stream, int count)
		{
			if (count == 0)
			{
				return Array.Empty<float>();
			}
			byte[] array = stream.ReadBytes(count * 4);
			if (array.Length != 4 * count)
			{
				throw new EndOfStreamException();
			}
			float[] array2 = new float[count];
			Buffer.BlockCopy(array, 0, array2, 0, array.Length);
			float[] array3 = array2;
			foreach (float f in array3)
			{
				if (float.IsNaN(f) || float.IsInfinity(f))
				{
					throw new InvalidDataException("Invalid handoff sample");
				}
			}
			return array2;
		}

		private Passage(string path, FaceInfo info)
		{
			Binding = Path.GetFileNameWithoutExtension(path);
			using FileStream fileStream = File.OpenRead(path);
			using BinaryReader binaryReader = new BinaryReader(fileStream);
			if (Encoding.ASCII.GetString(binaryReader.ReadBytes(8)) != "BRDGK273")
			{
				throw new InvalidDataException("Handoff magic");
			}
			int num = binaryReader.ReadInt32();
			if (num < 64 || num > 12582912)
			{
				throw new InvalidDataException("Handoff size");
			}
			using DeflateStream input = new DeflateStream(fileStream, CompressionMode.Decompress);
			using BinaryReader binaryReader2 = new BinaryReader(input);
			int num2 = binaryReader2.ReadInt32();
			if (num2 < 1 || num2 > 98304)
			{
				throw new InvalidDataException("Header size");
			}
			h = JsonConvert.DeserializeObject<Header>(Encoding.UTF8.GetString(binaryReader2.ReadBytes(num2)));
			int num3 = info.joints.Length;
			if (h == null || h.model != info.model || h.cue != info.clip || h.bones == null || h.bones.Length != num3 || h.rate != 60f || !(h.lead > 0.5f) || !(h.lead < 4f) || !(h.tail > 0.5f) || !(h.tail < 4f) || h.inside != 1 + Mathf.RoundToInt(h.lead * h.rate) || h.outside != 1 + Mathf.RoundToInt(h.tail * h.rate))
			{
				throw new InvalidDataException("Handoff binding");
			}
			for (int i = 0; i < num3; i++)
			{
				if (h.bones[i] != info.joints[i])
				{
					throw new InvalidDataException("Handoff joint order");
				}
			}
			if (h.arm == null || h.arm.Length > num3 || h.armStart != info.start || h.armFrames != 1 + Mathf.RoundToInt((info.duration - h.armStart) * h.rate))
			{
				throw new InvalidDataException("Supporting arm");
			}
			int num4 = -1;
			int[] arm = h.arm;
			foreach (int num5 in arm)
			{
				if (num5 <= num4 || num5 >= num3 || h.bones[num5] == "Head_M" || h.bones[num5] == "Root_M")
				{
					throw new InvalidDataException("Invalid arm track");
				}
				num4 = num5;
			}
			width = 6 + 11 * num3;
			int num6 = h.armFrames * h.arm.Length * 10;
			int num7 = (h.inside + h.outside) * width;
			if (num != 4 + num2 + 4 * (10 * num3 + num7 + num6))
			{
				throw new InvalidDataException("Handoff shape");
			}
			posture = Read(binaryReader2, 10 * num3);
			animation = Read(binaryReader2, num7);
			nativeArm = Read(binaryReader2, num6);
			current = new float[width];
		}

		internal bool Sample(float time, float duration)
		{
			bool flag = time > duration;
			if (!flag && time >= 0f)
			{
				return false;
			}
			int num = (flag ? h.outside : h.inside) - 1;
			float num2 = Mathf.Clamp(flag ? ((time - duration) * h.rate) : ((float)num + time * h.rate), 0f, num);
			int num3 = Math.Min(num - 1, (int)num2);
			float num4 = num2 - (float)num3;
			int num5 = ((flag ? h.inside : 0) + num3) * width;
			for (int i = 0; i < width; i++)
			{
				float num6 = animation[num5 + i];
				current[i] = num6 + num4 * (animation[num5 + i + width] - num6);
			}
			return true;
		}

		internal void Put(int j, Transform joint, RestJoint live, bool absolute, Transform frame)
		{
			int num = 10 * j;
			int num2 = 6 + 11 * j;
			float num3 = 1f - Mathf.Clamp01(current[num2 + 10]);
			Vector3 vector = live.Position;
			Quaternion quaternion = live.Turn;
			Vector3 scale = live.Scale;
			float num4 = 1f;
			if (absolute)
			{
				Transform parent = joint.parent;
				num4 = parent.TransformVector(Vector3.right).magnitude / Mathf.Max(1E-06f, frame.lossyScale.x);
				vector = frame.InverseTransformPoint(parent.TransformPoint(vector));
				quaternion = Quaternion.Inverse(frame.rotation) * (parent.rotation * quaternion);
				scale *= num4;
			}
			Quaternion quaternion2 = Quaternion.SlerpUnclamped(Quaternion.identity, quaternion * Quaternion.Inverse(Rot27(posture, num + 3)), num3);
			Vector3 vector2 = Pos27(current, num2) + (vector - Pos27(posture, num)) * num3;
			Quaternion quaternion3 = quaternion2 * Rot27(current, num2 + 3);
			Vector3 vector3 = Pos27(current, num2 + 7) + (scale - Pos27(posture, num + 7)) * num3;
			if (absolute)
			{
				joint.SetPositionAndRotation(frame.TransformPoint(vector2), frame.rotation * quaternion3);
			}
			else
			{
				joint.SetLocalPositionAndRotation(vector2, quaternion3);
			}
			joint.localScale = vector3 / num4;
		}
	}

	private struct ProjectionSurface
	{
		internal SkinnedMeshRenderer Renderer;

		internal int Submesh;
	}

	private struct DeckTriangle
	{
		internal Vector3 A;

		internal Vector3 B;

		internal Vector3 C;

		internal float Inv;

		internal bool Height(Vector3 point, out float y)
		{
			Vector3 vector = point - A;
			float num = (vector.x * C.z - vector.z * C.x) * Inv;
			float num2 = (B.x * vector.z - B.z * vector.x) * Inv;
			y = A.y + B.y * num + C.y * num2;
			if (num >= -1E-05f && num2 >= -1E-05f)
			{
				return num + num2 <= 1.00001f;
			}
			return false;
		}
	}

	private sealed class ResidentIdle
	{
		private sealed class Foot
		{
			internal Transform Hip;

			internal Transform Knee;

			internal Transform Ankle;

			internal Transform Toe;

			internal Vector3 Contact;
		}

		private BridgeSceneStage _stage;

		private Transform[] _joints;

		private Transform _root;

		private Transform _pelvis;

		private Transform _head;

		private float[] _samples;

		private float[] _zero;

		private float[] _steps;

		private float[] _wrapDelta;

		private ushort[] _index;

		private ushort[] _data;

		private string[] _names;

		private int[] _shape;

		private int _frames;

		private int _smile = -1;

		private float _elapsed;

		private float _yaw;

		private Vector3 _shift;

		private Quaternion _correction;

		private bool _placed;

		private ResidentIdle _watch;

		private bool _watching;

		private Vector3 _referencePosition;

		private Vector3 _stationOrigin;

		private readonly Foot[] _feet = new Foot[2];

		internal string Model;

		internal float Duration;

		internal float Period;

		private Transform _headStyle;

		private Transform[] _styleRoots;

		private StrandPair[] _strands;

		internal bool InWatch => _watching;

		internal bool HasWatch => _watch != null;

		internal int AnimatedChannels => _index.Length;

		internal float Phase => _elapsed / Period;

		internal IEnumerable<Vector3> Footprints()
		{
			Foot[] feet = _feet;
			foreach (Foot foot in feet)
			{
				yield return _root.TransformPoint(foot.Contact);
			}
		}

		internal Transform Shoe(int side)
		{
			return _feet[side].Ankle;
		}

		internal Transform Tip(int side)
		{
			return _feet[side].Toe;
		}

		internal void BindLong(SpawnedDollActor actor, Transform[] proxy, Dictionary<string, int> ids)
		{
			_watch = Load(_stage, Path.Combine(_stage._assetsDir, "bridge_watch.bin"), actor, proxy, ids);
			if (_watch != null)
			{
				_elapsed = Period * Mathf.Repeat(0.66f + 0.381966f * (float)actor.Anchor, 1f);
			}
		}

		private ResidentIdle Advance(SpawnedDollActor actor, float dt)
		{
			if (!_placed)
			{
				return this;
			}
			float num = Mathf.Clamp(dt, 0f, 0.1f);
			if (_watching)
			{
				_watch._elapsed += num;
				if (_watch._elapsed < _watch.Period)
				{
					return _watch;
				}
				_elapsed = _watch._elapsed - _watch.Period;
				_watching = false;
			}
			else
			{
				_elapsed += num;
				if (_elapsed >= Period)
				{
					_elapsed = Mathf.Repeat(_elapsed, Period);
					if (_watch != null && _stage.StartWatch(actor.Anchor, _watch.Period))
					{
						_watching = true;
						_watch._elapsed = _elapsed;
						_elapsed = 0f;
						return _watch;
					}
				}
			}
			return this;
		}

		private static int Size(BinaryReader r, int max)
		{
			int num = r.ReadInt32();
			if (num < 0 || num > max)
			{
				throw new InvalidDataException("Resident channel count");
			}
			return num;
		}

		private static string Name(BinaryReader r)
		{
			int num = r.ReadUInt16();
			if (num < 1 || num > 1024)
			{
				throw new InvalidDataException("Resident name length");
			}
			return Encoding.UTF8.GetString(r.ReadBytes(num));
		}

		private static T[] Data<T>(BinaryReader r, int n, int bytes)
		{
			byte[] array = r.ReadBytes(checked(n * bytes));
			if (array.Length != n * bytes)
			{
				throw new EndOfStreamException();
			}
			T[] array2 = new T[n];
			Buffer.BlockCopy(array, 0, array2, 0, array.Length);
			return array2;
		}

		internal static ResidentIdle Load(BridgeSceneStage stage, string file, SpawnedDollActor actor, Transform[] proxy, Dictionary<string, int> ids)
		{
			string text = actor.MotionInstance?.GetType().GetProperty("SourceModel", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(actor.MotionInstance) as string;
			if (string.IsNullOrEmpty(text) || proxy == null || ids == null || !File.Exists(file))
			{
				return null;
			}
			using (FileStream fileStream = File.OpenRead(file))
			{
				using BinaryReader binaryReader = new BinaryReader(fileStream);
				if (Encoding.ASCII.GetString(binaryReader.ReadBytes(8)) != "BRIDLE01")
				{
					throw new InvalidDataException("Resident pack version");
				}
				int num = Size(binaryReader, 2048);
				for (int i = 0; i < num; i++)
				{
					string text2 = Name(binaryReader);
					float num2 = binaryReader.ReadSingle();
					Vector3 vector = new Vector3(binaryReader.ReadSingle(), binaryReader.ReadSingle(), binaryReader.ReadSingle());
					float yaw = binaryReader.ReadSingle();
					int num3 = Size(binaryReader, 16777216);
					if (num3 < 8 || num3 > fileStream.Length - fileStream.Position)
					{
						throw new InvalidDataException("Resident range");
					}
					if (text2 != text)
					{
						fileStream.Position += num3;
						continue;
					}
					if (binaryReader.ReadUInt32() != 827147346)
					{
						throw new InvalidDataException("Resident clip version");
					}
					int length = Size(binaryReader, 33554432);
					ResidentIdle residentIdle = new ResidentIdle
					{
						Model = text,
						_yaw = yaw,
						_stage = stage
					};
					using (MemoryStream stream = new MemoryStream(binaryReader.ReadBytes(num3 - 8), writable: false))
					{
						using DeflateStream input = new DeflateStream(stream, CompressionMode.Decompress);
						using BinaryReader r = new BinaryReader(input);
						residentIdle.Bind(r, length, actor, proxy, ids);
					}
					if (!(num2 > 0.2f) || !(num2 < 4f) || vector.sqrMagnitude > 1.5f)
					{
						throw new InvalidDataException("Invalid frame");
					}
					return residentIdle;
				}
			}
			return null;
		}

		private void BindHeadStyle(SpawnedDollActor actor, Transform[] proxy, Dictionary<string, int> ids)
		{
			if (!actor.HeadRenderer || !ids.TryGetValue("Head_M_Fight", out var value) || !ids.TryGetValue("Head_M_Dorm", out var value2) || (uint)value >= proxy.Length || (uint)value2 >= proxy.Length || !proxy[value] || proxy[value].parent != _head)
			{
				return;
			}
			Transform[] bones = actor.HeadRenderer.bones;
			if (Array.IndexOf(bones, proxy[value]) < 0 || Array.IndexOf(bones, proxy[value2]) >= 0)
			{
				return;
			}
			List<Transform> list = new List<Transform>();
			foreach (KeyValuePair<string, int> id in ids)
			{
				if ((!id.Key.StartsWith("HairFight_", StringComparison.Ordinal) && !id.Key.StartsWith("BangsFight_", StringComparison.Ordinal) && id.Key != "Head_M_Fight") || (uint)id.Value >= proxy.Length)
				{
					continue;
				}
				Transform transform = proxy[id.Value];
				if (!transform || transform.parent != _head || Array.IndexOf(_joints, transform) < 0)
				{
					continue;
				}
				Transform[] array = bones;
				foreach (Transform transform2 in array)
				{
					if ((bool)transform2 && (transform2 == transform || transform2.IsChildOf(transform)))
					{
						list.Add(transform);
						break;
					}
				}
			}
			if (list.Contains(proxy[value]) && list.Count != 1)
			{
				_headStyle = proxy[value];
				_styleRoots = list.ToArray();
				_strands = PairStyles(_head, ids, proxy, list);
				if (ids.TryGetValue("Neck_M_Fight", out var value3) && (uint)value3 < proxy.Length)
				{
					FitNape(actor.HeadRenderer, bones, _headStyle, proxy[value3]);
				}
			}
		}

		internal void ShowHeadStyle()
		{
			if (!_headStyle)
			{
				return;
			}
			float x = _headStyle.localScale.x;
			if (x < 0.001f || x > 0.025f)
			{
				return;
			}
			Vector3 localPosition = _headStyle.localPosition;
			Transform[] styleRoots = _styleRoots;
			foreach (Transform transform in styleRoots)
			{
				if (!((transform.localScale - Vector3.one * x).sqrMagnitude > 1E-07f))
				{
					transform.localPosition = localPosition + (transform.localPosition - localPosition) / x;
					transform.localScale /= x;
				}
			}
			StrandPair[] strands = _strands;
			for (int i = 0; i < strands.Length; i++)
			{
				strands[i].Follow();
			}
		}

		private void Bind(BinaryReader r, int length, SpawnedDollActor actor, Transform[] proxy, Dictionary<string, int> ids)
		{
			_root = actor.Root.transform;
			_pelvis = Joint("Root_M");
			_head = Joint("Head_M");
			for (int i = 0; i < 2; i++)
			{
				string text = ((i == 0) ? "_L" : "_R");
				_feet[i] = new Foot
				{
					Hip = Joint("Hip" + text),
					Knee = Joint("Knee" + text),
					Ankle = Joint("Ankle" + text)
				};
				if (ids.TryGetValue("Toes" + text, out var value) && (uint)value < proxy.Length && (bool)proxy[value] && proxy[value].parent == _feet[i].Ankle)
				{
					_feet[i].Toe = proxy[value];
				}
			}
			_joints = new Transform[Size(r, 2048)];
			for (int j = 0; j < _joints.Length; j++)
			{
				_joints[j] = Joint(Name(r));
			}
			BindHeadStyle(actor, proxy, ids);
			_names = new string[Size(r, 512)];
			_shape = new int[_names.Length];
			Mesh mesh = (actor.HeadRenderer ? actor.HeadRenderer.sharedMesh : null);
			for (int k = 0; k < _names.Length; k++)
			{
				string text2 = Name(r);
				_names[k] = text2;
				int num = (mesh ? mesh.GetBlendShapeIndex(text2) : (-1));
				_shape[k] = num;
			}
			string[] array = new string[5] { "Mouth_Smile", "Mouth_SmileI", "Mouth_Smile_I_", "Mouth_Up", "Mouth_Confidence_Small_Left" };
			foreach (string value2 in array)
			{
				int num2 = Array.IndexOf(_names, value2);
				if (num2 >= 0 && _shape[num2] >= 0)
				{
					_smile = num2;
					break;
				}
			}
			_frames = Size(r, 2048);
			Duration = r.ReadSingle();
			if (_frames < 2 || !(Duration > 0.25f) || !(Duration < 20f))
			{
				throw new InvalidDataException("Resident timing");
			}
			Period = ((Duration < 2.5f) ? (Duration * 1.75f) : Duration);
			int num3 = Size(r, 65535);
			int num4 = Size(r, num3);
			if (num3 != _joints.Length * 10 + _names.Length || 4L * (long)num3 + 6L * (long)num4 + 2L * (long)num4 * _frames > length)
			{
				throw new InvalidDataException("Resident layout");
			}
			_zero = Data<float>(r, num3, 4);
			_samples = new float[num3];
			_index = Data<ushort>(r, num4, 2);
			_steps = Data<float>(r, num4, 4);
			_data = Data<ushort>(r, num4 * _frames, 2);
			ushort[] index = _index;
			for (int l = 0; l < index.Length; l++)
			{
				if (index[l] >= num3)
				{
					throw new InvalidDataException("Resident index");
				}
			}
			float[] array2 = (float[])_zero.Clone();
			float[] array3 = (float[])_zero.Clone();
			for (int m = 0; m < num4; m++)
			{
				array2[_index[m]] += (float)(int)_data[m * _frames] * _steps[m];
				array3[_index[m]] += (float)(int)_data[(m + 1) * _frames - 1] * _steps[m];
			}
			float num5 = 0f;
			for (int n = 0; n < _joints.Length; n++)
			{
				Transform parent = _joints[n];
				if (!_feet[0].Ankle.IsChildOf(parent) && !_feet[1].Ankle.IsChildOf(parent))
				{
					continue;
				}
				int num6 = 10 * n;
				int num7 = num6 + 3;
				float num8 = 0f;
				for (int num9 = num7; num9 < num7 + 4; num9++)
				{
					num8 += array2[num9] * array3[num9];
				}
				for (int num10 = num6; num10 < num6 + 10; num10++)
				{
					float num11 = ((num10 >= num7 && num10 < num7 + 4 && num8 < 0f) ? (0f - array2[num10]) : array2[num10]) - array3[num10];
					if (!(Mathf.Abs(num11) < 4E-06f))
					{
						num5 = Mathf.Max(num5, Mathf.Abs(num11));
						if (_wrapDelta == null)
						{
							_wrapDelta = new float[10 * _joints.Length];
						}
						_wrapDelta[num10] = num11;
					}
				}
			}
			if (num5 < 0.0004f)
			{
				_wrapDelta = null;
			}
			Transform Joint(string name)
			{
				if (!ids.TryGetValue(name, out var value3) || (uint)value3 >= proxy.Length || !proxy[value3])
				{
					throw new InvalidDataException("Missing resident bone " + name);
				}
				return proxy[value3];
			}
		}

		private void Sample()
		{
			Array.Copy(_zero, _samples, _samples.Length);
			float num = Phase * (float)(_frames - 1);
			int num2 = (int)num;
			int num3 = Math.Min(num2 + 1, _frames - 1);
			float num4 = num - (float)num2;
			int num5 = 0;
			int num6 = 0;
			while (num6 < _index.Length)
			{
				int num7 = _data[num5 + num2];
				_samples[_index[num6]] += ((float)num7 + (float)(_data[num5 + num3] - num7) * num4) * _steps[num6];
				num6++;
				num5 += _frames;
			}
			float num8 = (1f - Phase) * Period;
			if (_wrapDelta != null && num8 < 0.18f)
			{
				float num9 = Mathf.SmoothStep(1f, 0f, num8 / 0.18f);
				for (int i = 0; i < _wrapDelta.Length; i++)
				{
					_samples[i] += _wrapDelta[i] * num9;
				}
			}
			int num10 = 0;
			int num11 = 0;
			while (num10 < _joints.Length)
			{
				Transform obj = _joints[num10];
				obj.localPosition = new Vector3(_samples[num11], _samples[num11 + 1], _samples[num11 + 2]);
				obj.localRotation = new Quaternion(_samples[num11 + 3], _samples[num11 + 4], _samples[num11 + 5], _samples[num11 + 6]).normalized;
				obj.localScale = new Vector3(_samples[num11 + 7], _samples[num11 + 8], _samples[num11 + 9]);
				num10++;
				num11 += 10;
			}
		}

		private void Expression(SpawnedDollActor actor)
		{
			SkinnedMeshRenderer headRenderer = actor.HeadRenderer;
			if (!headRenderer || actor.FaceWeights == null)
			{
				return;
			}
			int num = _joints.Length * 10;
			for (int i = 0; i < _names.Length; i++)
			{
				int num2 = _shape[i];
				if (num2 >= 0 && num2 < actor.FaceWeights.Length)
				{
					string text = _names[i];
					float num3 = _samples[num + i];
					if (text.StartsWith("Eyes_Close", StringComparison.Ordinal))
					{
						num3 = Mathf.Max(num3, headRenderer.GetBlendShapeWeight(num2));
					}
					else if (text.StartsWith("Brow_In_Down", StringComparison.Ordinal))
					{
						num3 *= 0.48f;
					}
					else if (text == "Eyes_Suprise" || text == "Eyes_Surprise")
					{
						num3 *= 0.5f;
					}
					else if (i == _smile)
					{
						num3 = ((text == "Mouth_Smile") ? Mathf.Clamp(17f + 0.55f * num3, 17f, 52f) : Mathf.Clamp(9f + 0.7f * num3, 9f, 37f));
					}
					if (Mathf.Abs(headRenderer.GetBlendShapeWeight(num2) - num3) > 0.003f)
					{
						headRenderer.SetBlendShapeWeight(num2, num3);
					}
					actor.FaceWeights[num2] = num3;
				}
			}
		}

		private Vector2 MeasureSoles(Vector3 offset)
		{
			float y = _root.localScale.y;
			Matrix4x4 matrix4x = Matrix4x4.TRS(_root.localPosition, _root.localRotation, _root.localScale);
			float[] array = new float[2]
			{
				float.PositiveInfinity,
				float.PositiveInfinity
			};
			Vector3 vector = _root.InverseTransformPoint(_feet[0].Ankle.position);
			Vector3 vector2 = _root.InverseTransformPoint(_feet[1].Ankle.position);
			try
			{
				SkinnedMeshRenderer[] componentsInChildren = _root.GetComponentsInChildren<SkinnedMeshRenderer>(includeInactive: true);
				foreach (SkinnedMeshRenderer skinnedMeshRenderer in componentsInChildren)
				{
					Mesh sharedMesh = skinnedMeshRenderer.sharedMesh;
					if (!sharedMesh || !sharedMesh.isReadable)
					{
						continue;
					}
					Transform[] bones = skinnedMeshRenderer.bones;
					int[] array2 = new int[bones.Length];
					bool flag = false;
					for (int j = 0; j < bones.Length; j++)
					{
						for (int k = 0; k < 2; k++)
						{
							if ((bool)bones[j] && bones[j].IsChildOf(_feet[k].Ankle))
							{
								array2[j] = k + 1;
								flag = true;
							}
						}
					}
					if (!flag)
					{
						continue;
					}
					BoneWeight[] boneWeights = sharedMesh.boneWeights;
					if (boneWeights.Length != sharedMesh.vertexCount)
					{
						continue;
					}
					Matrix4x4[] bindposes = sharedMesh.bindposes;
					Vector3[] vertices = sharedMesh.vertices;
					if (bindposes.Length != bones.Length)
					{
						continue;
					}
					Matrix4x4[] array3 = new Matrix4x4[bones.Length];
					Matrix4x4 worldToLocalMatrix = _root.worldToLocalMatrix;
					for (int l = 0; l < bones.Length; l++)
					{
						if ((bool)bones[l])
						{
							array3[l] = worldToLocalMatrix * bones[l].localToWorldMatrix * bindposes[l];
						}
					}
					for (int m = 0; m < boneWeights.Length && m < vertices.Length; m++)
					{
						int boneIndex = boneWeights[m].boneIndex0;
						if ((uint)boneIndex < array2.Length && array2[boneIndex] != 0 && !(boneWeights[m].weight0 < 0.3f))
						{
							int num = array2[boneIndex] - 1;
							BoneWeight boneWeight = boneWeights[m];
							Vector3 point = vertices[m];
							Vector3 vector3 = array3[boneIndex].MultiplyPoint3x4(point) * boneWeight.weight0;
							if (boneWeight.weight1 > 0f)
							{
								vector3 += array3[boneWeight.boneIndex1].MultiplyPoint3x4(point) * boneWeight.weight1;
							}
							if (boneWeight.weight2 > 0f)
							{
								vector3 += array3[boneWeight.boneIndex2].MultiplyPoint3x4(point) * boneWeight.weight2;
							}
							if (boneWeight.weight3 > 0f)
							{
								vector3 += array3[boneWeight.boneIndex3].MultiplyPoint3x4(point) * boneWeight.weight3;
							}
							Vector3 vector4 = ((num == 0) ? vector : vector2);
							if (!(vector3.y > vector4.y + 0.01f) && !((vector3 - vector4).sqrMagnitude >= 0.15f))
							{
								Vector3 point2 = matrix4x.MultiplyPoint3x4(vector3 + offset);
								array[num] = Mathf.Min(array[num], (point2.y - _stage.DeckLevel(point2, _root.localPosition.y)) / y);
							}
						}
					}
				}
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("[Bridge] Sole measurement unavailable: " + ex.Message);
			}
			return new Vector2(array[0], array[1]);
		}

		internal void Apply(SpawnedDollActor actor, float dt)
		{
			AdjutantGaze sight = actor.Sight;
			Vector3 vector = (_placed ? Vector3.zero : _root.InverseTransformPoint(Eye()));
			ResidentIdle residentIdle = Advance(actor, dt);
			residentIdle.Sample();
			residentIdle.ShowHeadStyle();
			if (!_placed)
			{
				_correction = Quaternion.AngleAxis(0f - _yaw, _root.up);
				_referencePosition = _pelvis.localPosition;
				_stationOrigin = _root.InverseTransformPoint(_pelvis.position);
			}
			_pelvis.rotation = _correction * _pelvis.rotation;
			if (!_placed)
			{
				Vector3 vector2 = vector - _root.InverseTransformPoint(Eye());
				_shift = new Vector3(vector2.x, 0f, vector2.z);
				if (actor.AtTable)
				{
					Vector3 vector3 = _root.InverseTransformPoint((_feet[0].Ankle.position + _feet[1].Ankle.position) * 0.5f);
					_shift = new Vector3(0f - vector3.x, 0f, 0f - vector3.z);
				}
				Vector2 vector4 = MeasureSoles(_shift);
				float num = Mathf.Min(vector4.x, vector4.y);
				Vector3 shift = _shift;
				if (!float.IsInfinity(num))
				{
					shift.y = 0f - num;
				}
				if (!actor.AtTable && _stage.FrameResident(actor, shift))
				{
					vector4 = MeasureSoles(_shift);
					num = Mathf.Min(vector4.x, vector4.y);
				}
				if (!float.IsInfinity(num))
				{
					_shift.y = 0f - num;
				}
				_placed = true;
				_pelvis.position += _root.TransformVector(_shift);
				Foot[] feet = _feet;
				foreach (Foot foot in feet)
				{
					foot.Contact = _root.InverseTransformPoint(foot.Ankle.position);
				}
				Plugin.Log.LogInfo("[Bridge] Lounge idle " + Model + " period=" + Period + " eyes=" + _root.InverseTransformPoint(Eye()).ToString("F4") + " prior=" + vector.ToString("F4"));
			}
			else
			{
				Vector3 vector5 = _pelvis.parent.TransformVector(_pelvis.localPosition - _referencePosition);
				_pelvis.position = _root.TransformPoint(_stationOrigin + _shift) + _correction * vector5;
			}
			residentIdle.Expression(actor);
			if (sight?.Guides != null)
			{
				foreach (var guide in sight.Guides) guide.Capture();
			}
			Vector3 Eye()
			{
				if (!(sight?.Left) || !sight.Right)
				{
					return _head.position;
				}
				return (sight.Left.position + sight.Right.position) * 0.5f;
			}
		}
	}

	private sealed class ResidentOutfit
	{
		private sealed class Rule
		{
			public string model;

			public string[] gear;

			public string[] hands;
		}

		private readonly HashSet<string> _stowed = new HashSet<string>(StringComparer.Ordinal);

		internal readonly int[] Protected;

		internal bool Stowed(string joint)
		{
			return _stowed.Contains(joint);
		}

		internal ResidentOutfit(Transform[] joints, FaceTrack track, string directory, ICollection<string> props)
		{
			string path = Path.Combine(directory, "resident-equipment.json");
			Rule rule = null;
			FaceInfo info = track.Info;
			if (File.Exists(path))
			{
				try
				{
					Dictionary<string, Rule> dictionary = JsonConvert.DeserializeObject<Dictionary<string, Rule>>(File.ReadAllText(path));
					string key = info.model + (info.clip.EndsWith("_Aroud", StringComparison.Ordinal) ? ".around" : "");
					if (dictionary.TryGetValue(key, out var value) && value?.model == info.model)
					{
						rule = value;
					}
				}
				catch (Exception ex)
				{
					Plugin.Log?.LogWarning("[Contact] Wardrobe hints unavailable: " + ex.Message);
				}
			}
			HashSet<string> hashSet = new HashSet<string>(rule?.gear ?? Array.Empty<string>(), StringComparer.Ordinal);
			HashSet<string> hashSet2 = new HashSet<string>(rule?.hands ?? Array.Empty<string>(), StringComparer.Ordinal);
			HashSet<Transform> hashSet3 = new HashSet<Transform>();
			HashSet<Transform> hashSet4 = new HashSet<Transform>();
			for (int i = 0; i < joints.Length; i++)
			{
				Transform transform = joints[i];
				string text = info.joints[i];
				if (props != null && props.Contains(text)) continue;
				Vector3 localScale = transform.localScale;
				Vector3 localPosition = transform.localPosition;
				if (Mathf.Max(Mathf.Abs(localScale.x), Mathf.Max(Mathf.Abs(localScale.y), Mathf.Abs(localScale.z))) <= 0.2f || (localPosition.sqrMagnitude > 4f && text != "Root_M"))
				{
					hashSet3.Add(transform);
					hashSet4.Add(transform);
				}
				if (hashSet.Contains(text) || text.StartsWith("Weapon_", StringComparison.OrdinalIgnoreCase))
				{
					hashSet4.Add(transform);
				}
				if (((text == "Scapula_R" && hashSet2.Contains("R")) || (text == "Scapula_L" && hashSet2.Contains("L"))) && (track.PassageData == null || !track.PassageData.Authored(i)))
				{
					hashSet4.Add(transform);
				}
			}
			List<int> list = new List<int>();
			for (int j = 0; j < joints.Length; j++)
			{
				bool flag = false;
				Transform transform2 = joints[j];
				while ((bool)transform2)
				{
					if (hashSet4.Contains(transform2))
					{
						flag = true;
					}
					if (hashSet3.Contains(transform2))
					{
						_stowed.Add(info.joints[j]);
						break;
					}
					transform2 = transform2.parent;
				}
				if (flag)
				{
					list.Add(j);
				}
			}
			Protected = list.ToArray();
		}

		internal void Apply(Transform[] joints, RestJoint[] live)
		{
			int[] array = Protected;
			foreach (int num in array)
			{
				live[num].Restore(joints[num]);
			}
		}
	}

	private sealed class SpawnedDollActor
	{
		internal AdjutantGaze Sight;

		internal StandingPose Stance;

		internal ResidentIdle Resident;

		public string ChoiceId;

		public int Anchor = -1;

		public MapPost Post;

		public GameObject Root;

		public int OwnerBodyId;

		internal object Catalog;

		internal object Variant;

		public object RigInstance;

		internal object WardrobePack;

		internal readonly SkinnedMeshRenderer[] Slots = new SkinnedMeshRenderer[3];

		private IDisposable _residentSkin;

		private bool _usingResident;

		internal Transform[] Joints;

		internal Dictionary<string, int> JointIndex;

		public MethodInfo PoseMethod;

		public PropertyInfo AnimTimeProp;

		public object MotionInstance;

		public MethodInfo ApplyFacialEngineMethod;

		public MethodInfo FallbackApplyExprMethod;

		public SkinnedMeshRenderer HeadRenderer;

		public float[] FaceWeights;

		public readonly List<Tuple<object, SkinnedMeshRenderer>> RegisteredLayers = new List<Tuple<object, SkinnedMeshRenderer>>();

		private readonly object[] _poseArgs = new object[8] { false, false, true, false, false, true, false, 0f };

		public bool AtTable => Anchor >= 0;

		internal void SetResidentSkin(bool enabled)
		{
			if (enabled == _usingResident)
			{
				return;
			}
			_usingResident = enabled;
			if (!enabled)
			{
				_residentSkin?.Dispose();
				_residentSkin = null;
				return;
			}
			try
			{
				_residentSkin = (WardrobePack?.GetType().GetMethod("BindResidentSkin", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))?.Invoke(WardrobePack, new object[3] { RigInstance, Slots, FaceWeights }) as IDisposable;
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("[Bridge] Resident bindings unavailable for " + ChoiceId + ": " + ex.GetBaseException().Message);
			}
		}

		public void StepPose(bool skipSecondary = false, bool halfRateSecondary = false)
		{
			if (RigInstance == null || PoseMethod == null || Root == null || !Root.activeInHierarchy)
			{
				return;
			}
			try
			{
				_poseArgs[4] = skipSecondary;
				_poseArgs[6] = halfRateSecondary;
				PoseMethod.Invoke(RigInstance, _poseArgs);
				if (HeadRenderer != null && FaceWeights != null && MotionInstance != null && AnimTimeProp != null)
				{
					float num = (float)AnimTimeProp.GetValue(RigInstance, null);
					if (ApplyFacialEngineMethod != null)
					{
						ApplyFacialEngineMethod.Invoke(null, new object[12]
						{
							MotionInstance, HeadRenderer, true, false, num, FaceWeights, OwnerBodyId, "elmo_bridge", ChoiceId, null,
							false, true
						});
					}
					else if (FallbackApplyExprMethod != null)
					{
						FallbackApplyExprMethod.Invoke(MotionInstance, new object[5] { HeadRenderer, num, true, FaceWeights, false });
					}
				}
			}
			catch
			{
			}
		}

		public void DestroyActor()
		{
			Catalog = (Variant = null);
			if ((bool)Root)
			{
				Root.SetActive(value: false);
			}
			Post?.Release();
			foreach (Tuple<object, SkinnedMeshRenderer> registeredLayer in RegisteredLayers)
			{
				try
				{
					registeredLayer.Item1.GetType().GetMethod("Unregister", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.Invoke(registeredLayer.Item1, new object[1] { registeredLayer.Item2 });
				}
				catch
				{
				}
			}
			RegisteredLayers.Clear();
			SetResidentSkin(enabled: false);
			WardrobePack = null;
			if (RigInstance is IDisposable disposable)
			{
				try
				{
					disposable.Dispose();
				}
				catch
				{
				}
			}
			RigInstance = null;
			if (Root != null)
			{
				UnityEngine.Object.Destroy(Root);
			}
			Root = null;
		}
	}

	public sealed class CharacterOptionItem
	{
		public string ChoiceId;

		public string CharacterName;

		public string DisplayLabel;

		public string RoleId;

		public string CardId;
	}

	private sealed class StandingPose
	{
		internal string Style;

		internal Transform Root;

		internal Transform Spine;

		internal Transform Chest;

		internal Transform Pelvis;

		internal readonly StandingArm[] Arms = new StandingArm[2];

		internal Quaternion TorsoPose;

		internal Quaternion ChestPose;

		internal bool Applied;

		internal float Phase;
	}

	private sealed class StandingArm
	{
		internal Transform Collar;

		internal Transform Shoulder;

		internal Transform Elbow;

		internal Transform Wrist;

		internal Transform Hip;

		internal Transform Index;

		internal Transform Pinky;

		internal Quaternion CollarPose;

		internal Quaternion UpperPose;

		internal Quaternion LowerPose;

		internal Quaternion HandPose;

		internal bool Left;

		internal void Store()
		{
			if (Collar != null)
			{
				CollarPose = Collar.localRotation;
			}
			UpperPose = Shoulder.localRotation;
			LowerPose = Elbow.localRotation;
			HandPose = Wrist.localRotation;
		}

		internal void Restore()
		{
			if (Collar != null)
			{
				Collar.localRotation = CollarPose;
			}
			if (Shoulder != null)
			{
				Shoulder.localRotation = UpperPose;
			}
			if (Elbow != null)
			{
				Elbow.localRotation = LowerPose;
			}
			if (Wrist != null)
			{
				Wrist.localRotation = HandPose;
			}
		}
	}

	private sealed class StrandPair
	{
		internal Transform[] Mesh;

		internal Transform[] Driver;

		internal void Follow()
		{
			int num = Mesh.Length - 1;
			int num2 = Driver.Length - 1;
			for (int i = 0; i < num; i++)
			{
				float num3 = Mathf.Clamp(((float)i + 0.5f) * (float)num2 / (float)num - 0.5f, 0f, num2 - 1);
				int num4 = (int)num3;
				Vector3 toDirection = Vector3.Lerp(Segment(num4), Segment(Mathf.Min(num4 + 1, num2 - 1)), num3 - (float)num4);
				Vector3 fromDirection = Mesh[i + 1].position - Mesh[i].position;
				if (fromDirection.sqrMagnitude > 1E-08f && toDirection.sqrMagnitude > 0.5f)
				{
					Mesh[i].rotation = Quaternion.FromToRotation(fromDirection, toDirection) * Mesh[i].rotation;
				}
			}
			Vector3 Segment(int num5)
			{
				return (Driver[num5 + 1].position - Driver[num5].position).normalized;
			}
		}
	}

	private sealed class SurfaceGroup
	{
		public string probe;

		public float gain;

		public bool spot;

		public float[] smo;

		public int rail;

		public int deck;
	}

	private sealed class SurfaceEntry
	{
		public string name;

		public string material;

		public int mesh;

		public int triangles;

		public int[] runs;

		public float[] irradiance;

		public byte[] ambient;
	}

	private sealed class SurfaceResponse
	{
		public float slope;

		public float[] bias;
	}

	private sealed class SurfaceBindings
	{
		public SurfaceGroup[] groups;

		public SurfaceEntry[] instances;

		public Dictionary<string, SurfaceResponse> response;
	}

	private sealed class TableLayer
	{
		public Transform Node;

		public Material Surface;

		public Vector4 Tint;

		public void SetGain(float gain)
		{
			Vector4 tint = Tint;
			tint.w *= gain;
			Surface.SetVector(BaseColorId, tint);
		}
	}

	private struct WindowShaft
	{
		public string Node;

		public Vector3 Center;

		public Vector4 Tint;

		public int Queue;

		public WindowShaft(int index, float x, float y, float z, int r, int g, int b, int a, int queue)
		{
			Node = "VFXMesh_light_CM" + ((index == 0) ? "" : (" (" + index + ")"));
			Center = new Vector3(x, y, z);
			Tint = new Vector4(r, g, b, a) * 0.003921569f;
			Queue = queue;
		}
	}

	private OpticMotion _optic;

	private Vector3 _opticPivot;

	private float _opticRoll;

	private float _opticYaw;

	private Vector3 _beamFocus;

	private Vector4 _companionFraming = new Vector4(0.094f, -0.146f, 87f, 39f);

	internal Vector2 ReceiverScale = new Vector2(1.36f, 1.35f);

	internal float CompanionDistance = 0.702f;

	internal float ReceiverDrop = 17f;

	internal float ReceiverTilt;

	private Vector2 _restReceiver = new Vector2(0.174f, 0.615f);

	private RenderTexture _contact;

	private RenderTexture _roomZ;

	private Material _writeZ;

	private Mesh _contactMesh;

	private Material _contactPass;

	private CommandBuffer _afterCabin;

	private static readonly Vector3[] ChartSeats = new Vector3[4]
	{
		new Vector3(-17.824f, -0.998f, -0.18f),
		new Vector3(-14.315f, -0.998f, 1.79f),
		new Vector3(-10.7f, -0.998f, 0.184f),
		new Vector3(-11.535f, -0.998f, -1.776f)
	};

	private static readonly Vector3 ChartOverhead = new Vector3(-14.58f, 3.59f, 0f);

	private float _rosterSeconds;

	private float _nextWatch = 3.45f;

	private int _nextReader;

	private Material _heelShade;

	private Material _bodyShade;

	private Mesh _footprint;

	private Vector3 AntOrigin = new Vector3(-3.079585f, 1.582029f, 0.630348f);

	private Quaternion _antMotionBasis = Quaternion.identity;

	private Vector3 _antPivot16x9;

	private Quaternion _antFacing16x9;

	private Quaternion _antDrift16x9;

	private float _antAspect;

	private Quaternion AntRest = Quaternion.LookRotation(new Vector3(0.287915f, 0.071449f, 0.954984f), new Vector3(-0.117237f, 0.992335f, -0.038907f));

	private const float AntScale = 0.239f;

	private const float AntCycle = 12.833275f;

	private Transform _antBody;

	private Transform _antEye;

	private Transform _antRing;

	private Transform _antAlert;

	private Transform _antLift;

	private Transform _antShadow;

	private Transform _antSmallGlow;

	private Transform _antWideGlow;

	private Quaternion _antRingBase;

	private Material _antLiftMat;

	private Material _antIdleBeam;

	private Material _antPulseMat;

	private Vector3 _antIdleColor;

	private Vector3 _antShadowDirection;

	private float _antClock;

	private Mesh _antPose;

	private Mesh _antRim;

	private Vector3[] _antBindVertices;

	private Vector3[] _antBindNormals;

	private Vector3[] _antVertices;

	private Vector3[] _antNormals;

	private Vector3[] _antRimVertices;

	private Vector3[] _antRimNormal;

	private Vector3[] _antRestRimNormal;

	private Vector4[] _antTangents;

	private Vector4[] _antRestTangents;

	private Transform _antPlume;

	private Transform _antCore;

	private Material _antHotMat;

	private Material _antMarkMat;

	private Material _antHaloMat;

	private readonly List<AntLeg> _antAntennae = new List<AntLeg>(2);

	private readonly List<AntLeg> _antVisor = new List<AntLeg>(2);

	private readonly List<AntLeg> _antLegs = new List<AntLeg>(4);

	private static readonly Vector4[] AntFlight = new Vector4[23]
	{
		new Vector4(0f, -1.7f, 0f, 0f),
		new Vector4(0.67f, 6.5f, -0.7f, -4f),
		new Vector4(1.51f, -3.9f, -0.4f, 1f),
		new Vector4(2.37f, 6.5f, -0.7f, -4f),
		new Vector4(3.17f, -3.9f, -0.4f, 1f),
		new Vector4(4.17f, 6.5f, -0.7f, -4f),
		new Vector4(4.89f, -2.4f, -0.3f, 1f),
		new Vector4(4.95f, -2.4f, -0.3f, 1f),
		new Vector4(5.02f, 15.4f, 0.3f, -6f),
		new Vector4(5.095f, 35.7f, 0.8f, -10f),
		new Vector4(5.18f, 22.4f, 2.7f, -7f),
		new Vector4(5.29f, -7.7f, 3.3f, 8f),
		new Vector4(5.37f, -18.9f, -1.7f, 18f),
		new Vector4(5.45f, 2.3f, 4.7f, 0f),
		new Vector4(5.56f, 41.9f, 11.2f, -10f),
		new Vector4(5.625f, 37.4f, 21.6f, -4f),
		new Vector4(5.7f, 39.9f, 30.5f, 9f),
		new Vector4(5.78f, 13f, 28.2f, 16f),
		new Vector4(5.86f, -14.7f, 28.3f, 1f),
		new Vector4(5.96f, -12.5f, 17.1f, 1f),
		new Vector4(6.08f, -7f, 2.7f, 2f),
		new Vector4(6.23f, -4f, -0.8f, 1f),
		new Vector4(6.4166374f, -1.7f, 0f, 0f)
	};

	private DockLightState _dockLights;

	private GameObject _dockFittings;

	private readonly List<HangingPanel> _panels = new List<HangingPanel>();

	private GameObject _panelOwner;

	private FaceTake _take;

	private FaceTrack _recentTake;

	private float _zoomTarget;

	private float _faceZoom;

	private int _lastTouchFrame = -1;

	private string _lastTake;

	private FaceLibrary _faceAssets;

	private StudioLens _cinematicLens;

	private bool _gazeEnabled = true;

	private ProjectionMesh _projectionFilm;

	private ProjectionMesh _projectionRays;

	private Vector2 _projectionAxis;

	private float _projectionPower;

	private bool _lightUnavailable;

	private readonly Vector3[] _beamCorners = new Vector3[4];

	private Material _opticScatter;

	private string _previewRole;

	private static BridgeSceneStage _portraitOwner;

	private static object _litSubject;

	private static FieldInfo _subjectAnchor;

	private static FieldInfo _sunDir;

	private static FieldInfo _shadowDir;

	private static FieldInfo _sunColor;

	private static FieldInfo _keyColor;

	private static FieldInfo _coefficients;

	private static FieldInfo _decode;

	private static FieldInfo _lampPos;

	private static FieldInfo _lampColor;

	private static FieldInfo _lampCone;

	private static FieldInfo _lampAxis;

	private static FieldInfo _chosen;

	private static Func<SphericalHarmonicsL2, Quaternion, SphericalHarmonicsL2> _rotateLight;

	private static bool _studioFailed;

	private int _portraitFrames;

	private int _lampFrames;

	private static readonly Vector3[] FrontSH = new Vector3[9]
	{
		new Vector3(0.017288f, 0.029989f, 0.032593f),
		new Vector3(0.211686f, 0.285228f, 0.294789f),
		new Vector3(0.079003f, 0.114473f, 0.108265f),
		new Vector3(0.309062f, 0.408578f, 0.417123f),
		new Vector3(0.006617f, 0.009087f, 0.008657f),
		new Vector3(0.017891f, 0.027284f, 0.026172f),
		new Vector3(-0.001498f, -0.001564f, -0.001645f),
		new Vector3(0.009912f, 0.014093f, 0.014738f),
		new Vector3(-0.018041f, -0.024778f, -0.025585f)
	};

	private static readonly SphericalHarmonicsL2 SoftRoom = ReadSH();

	private const string ProjectionShaderName = "ElmoLounge/BridgeGarmentShadow";

	private const int ProjectionSize = 256;

	private const float ProjectionSpan = 0.336f;

	private CommandBuffer _projectionCommand;

	private RenderTexture _casterMask;

	private RenderTexture _receiverMask;

	private Material _projectionCast;

	private Material _projectionReceive;

	private Material _projectionMultiply;

	private bool _projectionEnabled = true;

	private GameObject _projectionActor;

	private readonly List<ProjectionSurface> _projectionSurfaces = new List<ProjectionSurface>(12);

	private const int FieldSize = 640;

	private const int Segments = 192;

	private const int MarkerSize = 512;

	private const float ChartWidth = 2.192f;

	private const float ChartDepth = 3.1f;

	private Transform _regionParent;

	private Material _region;

	private Texture2D _markers;

	private int _markerLayout;

	private Rect _mapInset;

	private float[] _heights;

	private float _nextRegionAttempt;

	private bool _regionFailed;

	private static readonly FieldInfo NativeContainer = AccessTools.Field(typeof(MatchMakerSelectionLocationScreen), "_locationButtonsContainer");

	private readonly List<DeckTriangle> _standingDeck = new List<DeckTriangle>();

	private readonly Dictionary<int, List<DeckTriangle>> _lowerDeck = new Dictionary<int, List<DeckTriangle>>();

	private const string DefaultDoll = "gfl2.groza.cn29186.base.default";

	public const int BridgeLayer = 28;

	public const string FollowPmcKey = "$follow_pmc";

	private const BindingFlags AllFlags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

	private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");

	private static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");

	private static readonly int RmoTexId = Shader.PropertyToID("_RMOTex");

	private static readonly int DissolveTexId = Shader.PropertyToID("_DissolveTex");

	private static readonly int RampMapId = Shader.PropertyToID("_RampMap");

	private static readonly int BaseMapStId = Shader.PropertyToID("_BaseMap_ST");

	private static readonly int RmoTexStId = Shader.PropertyToID("_RMOTex_ST");

	private static readonly int BumpMapStId = Shader.PropertyToID("_BumpMap_ST");

	private static readonly int DissolveTexStId = Shader.PropertyToID("_DissolveTex_ST");

	private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

	private static readonly int FinalTintId = Shader.PropertyToID("_FinalTint");

	private static readonly int EmissiveIntensityId = Shader.PropertyToID("_EmissiveIntensity");

	private static readonly int AoeSelectColorId = Shader.PropertyToID("_AoeSelectColor");

	private static readonly int DissolveIntensityId = Shader.PropertyToID("_DissolveIntensity");

	private static readonly int EnableHoloScanId = Shader.PropertyToID("_EnableHolographicScanline");

	private static readonly int HoloIntensityId = Shader.PropertyToID("_HolographicIntensity");

	private static readonly int HoloColorId = Shader.PropertyToID("_HolographicColor");

	private static readonly int HoloWidthId = Shader.PropertyToID("_HolographicWidth");

	private static readonly int TutorialColorId = Shader.PropertyToID("_TutorialColor");

	private static readonly int ConcealLerpId = Shader.PropertyToID("_ConcealLerp");

	private static readonly int TutorialId = Shader.PropertyToID("_Tutorial");

	private static readonly int OnHitColorId = Shader.PropertyToID("_OnHitColor");

	private static readonly int UseRampMapId = Shader.PropertyToID("_UseRampMap");

	private static readonly int UseGiFlattenId = Shader.PropertyToID("_UseGIFlatten");

	private ManualLogSource _log;

	private string _assetsDir;

	private AssetBundle _shaderBundle;

	private bool _ownsShaderBundle;

	private Material _alphaSealMat;

	private Mesh _alphaSealQuadMesh;

	private readonly RenderTexture[] _bloomPyramidRts = new RenderTexture[9];

	private readonly RenderTexture[] _frostedBlurRts = new RenderTexture[3];

	private readonly List<Material> _bloomMaterials = new List<Material>(12);

	private RenderTexture _stagePreAaRt;

	private Material _bridgeAaMaterial;

	private MaterialPropertyBlock _bridgeAaProps;

	private Mesh _bridgeAaTriangle;

	private Shader _bridgeAaShader;

	private bool _bridgeAaShaderProbed;

	private bool _bridgeAaActiveLogged;

	private bool _bridgeAaAllocFailed;

	private int _bridgeAaFailedW;

	private int _bridgeAaFailedH;

	private bool _bridgeAaBuiltActive;

	private bool _bridgeSsaaLogged;

	private static readonly int AaMainTexId = Shader.PropertyToID("_MainTex");

	private static readonly int AaMainTexTexelSizeId = Shader.PropertyToID("_MainTex_TexelSize");

	private static readonly int AaDitheringTexId = Shader.PropertyToID("_DitheringTex");

	private static readonly int AaDitheringCoordsId = Shader.PropertyToID("_Dithering_Coords");

	private static readonly int AaRenderViewportScaleFactorId = Shader.PropertyToID("_RenderViewportScaleFactor");

	private static readonly int AaUvTransformId = Shader.PropertyToID("_UVTransform");

	private RenderTexture _bridgeProbeCubemap;

	private CommandBuffer _afterEverythingCmd;

	private Canvas _hostUiCanvas;

	private int _lockedRenderW;

	private int _lockedRenderH;

	private int _pendingResizeW;

	private int _pendingResizeH;

	private int _pendingResizeStableFrames;

	private readonly Dictionary<string, Shader> _shaders = new Dictionary<string, Shader>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, Texture2D> _textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, Cubemap> _cubemaps = new Dictionary<string, Cubemap>(StringComparer.OrdinalIgnoreCase);

	private readonly List<ReflectionProbe> _bridgeProbes = new List<ReflectionProbe>();

	private bool _hasNativeBc6hProbes;

	private readonly List<Mesh> _meshes = new List<Mesh>();

	private List<Mesh> _finalizeStaticMeshes;

	private readonly List<Material> _materials = new List<Material>();

	private readonly List<ParticleSystem> _vfxParticles = new List<ParticleSystem>();

	private Mesh _localCardQuad;

	private readonly List<BridgeFloorMaterialEntry> _floorMaterials = new List<BridgeFloorMaterialEntry>();

	private Texture2D _whiteTex;

	private Texture2D _flatBumpTex;

	private Texture2D _midGreyTex;

	private Texture2D _softParticleTex;

	private BoxCollider _holoClickCollider;

	private MeshRenderer _skyDomeRenderer;

	private ReflectionProbe _bridgeProbe;

	public readonly Vector4[] GpuLightPos = new Vector4[32];

	public readonly Vector4[] GpuLightCol = new Vector4[32];

	public readonly Vector4[] GpuLightAtten = new Vector4[32];

	public readonly Vector4[] GpuLightSpot = new Vector4[32];

	private Vector4 _boxProjProbePos;

	private Vector4 _boxProjMin;

	private Vector4 _boxProjMax;

	private Vector3 _bridgeCamLocalPos;

	private Quaternion _bridgeCamLocalRot;

	private float _bridgeCamFov = 48.6f;

	private Vector3 _holoCamLocalPos;

	private Quaternion _holoCamLocalRot;

	private float _holoCamFov = 42f;

	private Vector3 _holoTableLocalCenter;

	private readonly Dictionary<string, Vector3> _sectorTableLocalOffsets = new Dictionary<string, Vector3>(StringComparer.OrdinalIgnoreCase);

	private SpawnedDollActor _adjutantActor;

	private readonly SpawnedDollActor[] _escortActors = new SpawnedDollActor[4];

	private float _nextActorSyncTime;

	private string _activeAdjutantDisplayName = "闪电";

	private Type _daType;

	private Type _echelonSettingsType;

	private Type _facialEngineType;

	private static bool _perfProfileResolved;

	private static bool _perfFallbackLogged;

	private static PropertyInfo _piStageMaxPixels;

	private static PropertyInfo _piStageMinScale;

	private static PropertyInfo _piStageMaxScale;

	private static PropertyInfo _piBridgePhysMode;

	private static PropertyInfo _piPerfInit;

	private static PropertyInfo _piPerfGen;

	private static PropertyInfo _piResolvedTier;

	private static int _cachedPerfGen = -1;

	private static int _cachedResolvedTier;

	private static float _cachedStageMaxPixels = 3686400f;

	private static float _cachedStageMinScale = 0.75f;

	private static float _cachedStageMaxScale = 1f;

	private static int _cachedBridgePhysMode = 1;

	private bool _selectionWanted;

	private bool _quietDrive;

	private float _handoffSweep;

	private float _selectionVelocity;

	private TableLayer[] _tableLayers;

	private float _tableSeconds;

	private bool _hasTableProjection;

	private BridgeTableAir _tableAir;

	private Material _tableLinear;

	private MeshRenderer[] _tableDraws;

	private MaterialPropertyBlock[] _tableEdges;

	private bool _requestTableLinear = true;

	private static FieldInfo _variantOwner;

	private static readonly WindowShaft[] WindowShafts = new WindowShaft[9]
	{
		new WindowShaft(7, -29.722063f, 0.644102f, -2.418197f, 229, 166, 110, 67, 3025),
		new WindowShaft(4, -19.205051f, 0.691529f, -3.980945f, 255, 177, 109, 21, 3025),
		new WindowShaft(2, -16.117716f, 0.930789f, -4.061329f, 255, 177, 109, 61, 3025),
		new WindowShaft(1, -12.735177f, 0.308101f, -3.125005f, 255, 177, 109, 61, 3025),
		new WindowShaft(0, -9.622751f, 0.787125f, -3.285446f, 255, 177, 109, 79, 3027),
		new WindowShaft(5, -6.56653f, 1.140874f, -3.904512f, 255, 177, 109, 61, 3027),
		new WindowShaft(3, -7.460013f, 0.826304f, -3.33898f, 255, 214, 144, 105, 3027),
		new WindowShaft(6, -3.509073f, 1.140747f, -4.032374f, 255, 177, 109, 61, 3027),
		new WindowShaft(8, -0.946918f, 2.973675f, 1.104737f, 114, 80, 51, 67, 3027)
	};

	private bool _dockVistaActive;

	private MeshRenderer[] _dockPanes;

	internal Vector4 ProjectionDrive { get; private set; }

	public bool ContactEnabled { get; set; } = true;

	public bool CabinScatterEnabled { get; set; } = true;

	public bool DockLightingEnabled
	{
		get
		{
			return _dockLights != null;
		}
		set
		{
			if (value && _dockVistaActive)
			{
				ApplyDockLighting();
			}
			else
			{
				RestoreDockLighting();
			}
		}
	}

	internal Shader EmissionShader
	{
		get
		{
			_shaders.TryGetValue("ElmoBridge/EmitterGlass", out var value);
			return value;
		}
	}

	internal bool FaceBusy
	{
		get
		{
			if (_take == null && !(_zoomTarget > 0f))
			{
				return _faceZoom > 0f;
			}
			return true;
		}
	}

	internal bool Performing => _take != null;

	public bool AdjutantGazeEnabled
	{
		get
		{
			return _gazeEnabled;
		}
		set
		{
			if (_gazeEnabled != value)
			{
				RestoreAdjutantGaze();
				_gazeEnabled = value;
			}
		}
	}

	internal string CurrentPortraitId => _adjutantActor?.ChoiceId;

	public bool PortraitLightEnabled { get; set; } = true;

	internal float ReceiverHeight => 2f * Mathf.Tan(0.5f * ((_bridgeCamFov > 1f) ? _bridgeCamFov : 28f) * (MathF.PI / 180f));

	public bool ProjectionShadowEnabled
	{
		get
		{
			return _projectionEnabled;
		}
		set
		{
			_projectionEnabled = value;
			if (!value)
			{
				_projectionCommand?.Clear();
				if (_projectionMultiply != null)
				{
					_projectionMultiply.SetTexture(BaseMapId, Texture2D.blackTexture);
				}
			}
		}
	}

	public float ProjectionShadowStrength { get; set; } = 0.34f;

	internal bool RegionReady => _region != null;

	public bool ResidentMotionEnabled { get; set; } = true;

	public BridgeManifest Manifest { get; private set; }

	public GameObject StageRoot { get; private set; }

	public Camera StageCamera { get; private set; }

	public RenderTexture StageRenderTexture { get; private set; }

	public RenderTexture StageDisplayTexture { get; private set; }

	public RenderTexture StageFrostedBlurTexture
	{
		get
		{
			if (!(_frostedBlurRts[2] != null))
			{
				return StageDisplayTexture;
			}
			return _frostedBlurRts[2];
		}
	}

	public BridgePlanarReflection PlanarReflection { get; private set; }

	public bool IsLoaded { get; private set; }

	public Vector4 MainLightDirVec { get; private set; } = new Vector4(0.7714f, 0.6018f, 0.2067f, 1f);

	public Vector4 MainLightColorVec { get; private set; } = new Vector4(0.94f, 0.95f, 0.95f, 1f);

	public int GpuLightCount { get; private set; }

	public bool IsHoloModeTarget { get; private set; }

	public float HoloFlightProgress { get; private set; }

	public bool IsHoloMapSettled
	{
		get
		{
			if (IsHoloModeTarget)
			{
				return HoloFlightProgress >= 0.94f;
			}
			return false;
		}
	}

	public string ActiveAdjutantDisplayName => _activeAdjutantDisplayName;

	internal float SelectionPhase { get; private set; }

	internal float SelectionWait { get; private set; }

	internal float SelectionMix => EaseSelection(SelectionPhase);

	public bool NaturalStandingEnabled { get; set; } = true;

	public bool TableLinearEnabled
	{
		get
		{
			if (_tableLinear != null)
			{
				return _requestTableLinear;
			}
			return false;
		}
		set
		{
			_requestTableLinear = value;
			if (!(_tableLinear == null) && _tableDraws != null)
			{
				for (int i = 4; i <= 5; i++)
				{
					MeshRenderer obj = _tableDraws[i];
					bool flag = value && _tableEdges[i] != null;
					obj.sharedMaterial = (flag ? _tableLinear : _tableLayers[i].Surface);
					obj.SetPropertyBlock(flag ? _tableEdges[i] : null);
					obj.enabled = !value || flag;
				}
				_tableDraws[7].sharedMaterial = (value ? _tableLinear : _tableLayers[7].Surface);
				Transform obj2 = _tableDraws[7].transform;
				obj2.localPosition = new Vector3(-14.375f, value ? (-0.233f) : (-0.242f), 0f);
				obj2.localScale = (value ? new Vector3(1.0163666f, 1f, 1.0306582f) : Vector3.one);
			}
		}
	}

	public bool WindowReflectionsEnabled { get; set; } = true;

	public bool DockVistaActive => _dockVistaActive;

	public event Action<RenderTexture> OnDisplayTextureChanged;

	private void LoadOpticClip()
	{
		if (!_antPose)
		{
			return;
		}
		try
		{
			_optic = new OpticMotion(Path.Combine(_assetsDir, "bridge_optic.bin"), _antBindVertices.Length);
			_log?.LogInfo("[Bridge] Companion Idle + Hint, 60 Hz, 13 joints, " + _antBindVertices.Length + " vertices.");
		}
		catch (Exception ex)
		{
			_log?.LogWarning("[Bridge] Companion track unavailable: " + ex.Message);
		}
	}

	private void SkinOptic()
	{
		OpticMotion optic = _optic;
		for (int i = 0; i < _antVertices.Length; i++)
		{
			int num = optic.Map[i];
			if (num != 0)
			{
				Quaternion quaternion = optic.Turn[num];
				_antVertices[i] = optic.Shift[num] + quaternion * _antBindVertices[i];
				_antNormals[i] = quaternion * _antBindNormals[i];
				_antRimNormal[i] = quaternion * _antRestRimNormal[i];
				if (i < _antTangents.Length)
				{
					Vector4 vector = _antRestTangents[i];
					Vector3 vector2 = quaternion * new Vector3(vector.x, vector.y, vector.z);
					_antTangents[i] = new Vector4(vector2.x, vector2.y, vector2.z, vector.w);
				}
			}
		}
		UploadAntSkin();
	}

	private void MoveCompanion(float dt)
	{
		StepSelection(dt);
		_optic.Advance(dt);
		float hintWeight = _optic.HintWeight;
		Quaternion bridgeCamLocalRot = _bridgeCamLocalRot;
		Vector3 vector = AntRest * (_optic.Shift[0] * 0.239f * (1f - 0.27f * hintWeight));
		Vector3 vector2 = _optic.Turn[0] * Vector3.forward;
		Vector3 vector3 = _optic.Turn[0] * Vector3.up;
		float num = Mathf.Asin(Mathf.Clamp(vector2.y, -1f, 1f));
		float num2 = Mathf.Atan2(vector3.x, vector3.y);
		_opticRoll = Mathf.Clamp((0f - num2) * 57.29578f - 0.8f, -5f, 5f);
		float num3 = (_quietDrive ? _handoffSweep : _optic.Sweep);
		float selectionMix = SelectionMix;
		float num4 = Mathf.Lerp(num3, 0.93f, selectionMix);
		if (selectionMix > 0f)
		{
			Vector3 b = AntRest * (Vector3.up * 0.006214f);
			vector = Vector3.Lerp(vector, b, 0.74f * selectionMix);
			_opticRoll *= 1f - 0.71f * selectionMix;
		}
		Vector3 vector4 = Quaternion.Inverse(bridgeCamLocalRot) * (_antPivot16x9 - _bridgeCamLocalPos);
		float num5 = 2f * Mathf.Tan(0.5f * _bridgeCamFov * (MathF.PI / 180f));
		float aspect = StageCamera.aspect;
		float num6 = 1080f * aspect;
		float companionDistance = CompanionDistance;
		float num7 = Mathf.Max(101f / companionDistance, num6 * (_companionFraming.x + 0.019f * num4));
		float num8 = 0.033f * Mathf.InverseLerp(1.7777778f, 1.3333334f, aspect);
		Vector3 vector5 = new Vector3((num7 - num6 * 0.5f) / 1080f, _companionFraming.y + num8 + 0.004f * num4, 1f / num5);
		_opticPivot = _bridgeCamLocalPos + bridgeCamLocalRot * (vector5 * (num5 * vector4.z * companionDistance)) + vector;
		if (selectionMix > 0f && HoloFlightProgress < 0.05f)
		{
			Vector3 vector6 = Vector3.ClampMagnitude(StageCamera.transform.localPosition - _bridgeCamLocalPos, 0.01f);
			_opticPivot += vector6 * (0.87f * selectionMix * (1f - Mathf.SmoothStep(0f, 1f, HoloFlightProgress * 20f)));
		}
		float num9 = Mathf.Clamp(num * 13f, -3.3f, 3.3f) * (1f - 0.76f * selectionMix);
		_opticYaw = Mathf.Lerp(47.5f, 31.5f, num4) + num9;
		ProjectionDrive = new Vector4(num3, (_optic.Shift[0].y - 0.026f) / 0.026f, num * 57.29578f - 0.9f, _opticRoll);
		SkinOptic();
		Transform parent = _antLift.parent;
		parent.localPosition = _optic.Shift[3] + _optic.Turn[3] * new Vector3(-0.001f, 0.091f, -0.053f);
		parent.localRotation = _optic.Turn[3];
		if (HoloFlightProgress < 0.221f)
		{
			float z = ReceiverDepth(_restReceiver);
			Vector3 target = StageCamera.ViewportToWorldPoint(new Vector3(_restReceiver.x, _restReceiver.y, z));
			AimCompanion(target);
		}
	}

	private float ReceiverDepth(Vector2 image)
	{
		Vector3 vector = StageCamera.transform.InverseTransformPoint(_antBody.parent.TransformPoint(_opticPivot));
		float f = Mathf.Atan2(0f - vector.x, vector.z) + MathF.PI / 180f * _opticYaw;
		float num = (2f * image.x - 1f) * Mathf.Tan(0.5f * StageCamera.fieldOfView * (MathF.PI / 180f)) * StageCamera.aspect;
		float num2 = Mathf.Sin(f);
		float num3 = Mathf.Cos(f);
		float value = (num2 * vector.z + num3 * vector.x) / Mathf.Max(0.18f, num2 + num3 * num);
		return Mathf.Max(StageCamera.nearClipPlane + 0.12f, Mathf.Clamp(value, 0.63f * vector.z, 1.035f * vector.z));
	}

	private void AimCompanion(Vector3 target)
	{
		Vector3 forward = _antBody.parent.InverseTransformPoint(target) - _opticPivot;
		Vector3 vector = (_antEye.localPosition - _optic.Pivot) * 0.239f;
		Vector3 vector2 = _antEye.localRotation * Vector3.forward;
		float num = Vector3.Dot(vector, vector2);
		float num2 = forward.sqrMagnitude - vector.sqrMagnitude + num * num;
		if (!(num2 <= 0.0001f) && !(forward.sqrMagnitude < 0.0001f))
		{
			Vector3 forward2 = vector + vector2 * (Mathf.Sqrt(num2) - num);
			Quaternion quaternion = Quaternion.LookRotation(forward, Vector3.up) * Quaternion.AngleAxis(_opticRoll, Vector3.forward) * Quaternion.Inverse(Quaternion.LookRotation(forward2, Vector3.up));
			_antBody.localRotation = quaternion;
			_antBody.localPosition = _opticPivot - quaternion * (_optic.Pivot * 0.239f);
			Transform antPlume = _antPlume;
			Transform antCore = _antCore;
			Quaternion quaternion2 = (_antAlert.rotation = StageCamera.transform.rotation);
			Quaternion rotation2 = (antCore.rotation = quaternion2);
			antPlume.rotation = rotation2;
		}
	}

	private void AttachContact()
	{
		if (_afterCabin != null && (bool)_contactMesh && (bool)_contact && _contact.IsCreated())
		{
			return;
		}
		ReleaseContact();
		if (!_dockVistaActive || !_shaders.TryGetValue("ElmoLounge/BridgeContact", out var value) || value == null || !value.isSupported || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat))
		{
			return;
		}
		_contact = new RenderTexture(StageRenderTexture.width / 2, StageRenderTexture.height / 2, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
		{
			name = "Bridge.ReceiverDepth",
			filterMode = FilterMode.Point,
			wrapMode = TextureWrapMode.Clamp
		};
		_contact.Create();
		_roomZ = new RenderTexture(_contact.width, _contact.height, 24, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
		{
			name = "Bridge.CabinZ",
			filterMode = FilterMode.Point,
			wrapMode = TextureWrapMode.Clamp
		};
		_roomZ.Create();
		_writeZ = new Material(value)
		{
			name = "Bridge.WriteZ"
		};
		_writeZ.SetFloat(ConcealLerpId, 0f);
		_contactPass = new Material(value)
		{
			name = "Bridge.Contact"
		};
		_contactPass.SetTexture(BaseMapId, _roomZ);
		_contactPass.SetTexture(BumpMapId, _contact);
		_afterCabin = new CommandBuffer
		{
			name = "Bridge.CabinContacts"
		};
		_contactMesh = new Mesh
		{
			name = "Bridge.ContactQuad"
		};
		_contactMesh.vertices = new Vector3[3]
		{
			new Vector3(-1f, -1f, 0f),
			new Vector3(-1f, 3f, 0f),
			new Vector3(3f, -1f, 0f)
		};
		_contactMesh.triangles = new int[3] { 0, 1, 2 };
		_contactMesh.UploadMeshData(markNoLongerReadable: true);
		_afterCabin.SetRenderTarget(_roomZ);
		_afterCabin.SetViewport(new Rect(0f, 0f, _roomZ.width, _roomZ.height));
		_afterCabin.ClearRenderTarget(clearDepth: true, clearColor: true, new Color(64f, 0f, 0f, 0f));
		int num = 0;
		MeshRenderer[] componentsInChildren = StageRoot.GetComponentsInChildren<MeshRenderer>(includeInactive: true);
		foreach (MeshRenderer meshRenderer in componentsInChildren)
		{
			bool flag = (bool)_antBody && (meshRenderer.transform == _antBody || (meshRenderer.transform.parent == _antBody && meshRenderer.name == "Dinergate.Outline"));
			if (!meshRenderer.enabled || (!flag && !meshRenderer.name.StartsWith("Batch_", StringComparison.Ordinal)))
			{
				continue;
			}
			Material[] sharedMaterials = meshRenderer.sharedMaterials;
			for (int j = 0; j < sharedMaterials.Length; j++)
			{
				if (!(sharedMaterials[j] == null) && sharedMaterials[j].renderQueue <= 2500)
				{
					_afterCabin.DrawRenderer(meshRenderer, _writeZ, j, 2);
					num++;
				}
			}
		}
		_log?.LogInfo("[Bridge] Cabin contact batches " + num);
		_afterCabin.SetRenderTarget(_contact);
		_afterCabin.SetViewport(new Rect(0f, 0f, _contact.width, _contact.height));
		_afterCabin.DrawMesh(_contactMesh, Matrix4x4.identity, _contactPass, 0, 0);
		_afterCabin.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
		_afterCabin.DrawMesh(_contactMesh, Matrix4x4.identity, _contactPass, 0, 1);
		BindContactPass();
	}

	private void BindContactPass()
	{
		if (_afterCabin == null || !StageCamera)
		{
			return;
		}
		CommandBuffer[] commandBuffers = StageCamera.GetCommandBuffers(CameraEvent.BeforeForwardAlpha);
		for (int i = 0; i < commandBuffers.Length; i++)
		{
			if (commandBuffers[i].name == _afterCabin.name)
			{
				return;
			}
		}
		StageCamera.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, _afterCabin);
	}

	internal void UpdateContact()
	{
		if (_dockVistaActive && (bool)_alphaSealQuadMesh && (bool)StageRenderTexture && (!_contactMesh || !_contact || !_contact.IsCreated()))
		{
			AttachContact();
		}
		if ((bool)_contactPass && (bool)StageRenderTexture)
		{
			int height = _contact.height;
			float z = 2f * Mathf.Tan(0.5f * StageCamera.fieldOfView * (MathF.PI / 180f)) / (float)height;
			float nearClipPlane = StageCamera.nearClipPlane;
			Vector4 value = new Vector4(_contact.width, height, z, (ContactEnabled && DockLightingEnabled) ? 0.91f : 0f);
			_contactPass.SetVector(BaseColorId, value);
			Transform transform = StageCamera.transform;
			Vector3 vector = StageRoot.transform.InverseTransformPoint(transform.position);
			_contactPass.SetVector(AoeSelectColorId, new Vector4(vector.x, vector.y, vector.z, (CabinScatterEnabled && DockLightingEnabled) ? 1 : 0));
			_contactPass.SetVector(BaseMapStId, StageRoot.transform.InverseTransformDirection(transform.right));
			_contactPass.SetVector(RmoTexStId, StageRoot.transform.InverseTransformDirection(transform.up));
			_contactPass.SetVector(BumpMapStId, StageRoot.transform.InverseTransformDirection(transform.forward));
			_writeZ.SetVector(FinalTintId, new Vector4(nearClipPlane, nearClipPlane / StageCamera.farClipPlane, SystemInfo.usesReversedZBuffer ? 1 : 0, 0f));
		}
	}

	private void ReleaseContact()
	{
		if ((bool)_contactMesh)
		{
			UnityEngine.Object.Destroy(_contactMesh);
		}
		_contactMesh = null;
		if (_afterCabin != null)
		{
			if ((bool)StageCamera)
			{
				StageCamera.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, _afterCabin);
			}
			_afterCabin.Release();
			_afterCabin = null;
		}
		if ((bool)_contactPass)
		{
			UnityEngine.Object.Destroy(_contactPass);
			_contactPass = null;
		}
		if ((bool)_writeZ)
		{
			UnityEngine.Object.Destroy(_writeZ);
			_writeZ = null;
		}
		if ((bool)_roomZ)
		{
			_roomZ.Release();
			UnityEngine.Object.Destroy(_roomZ);
			_roomZ = null;
		}
		if ((bool)_contact)
		{
			_contact.Release();
			UnityEngine.Object.Destroy(_contact);
			_contact = null;
		}
	}

	private bool StartWatch(int anchor, float duration)
	{
		if (_rosterSeconds < _nextWatch || HoloFlightProgress > 0.04f)
		{
			return false;
		}
		for (int i = 0; i < 4; i++)
		{
			int num = (_nextReader + i) % 4;
			SpawnedDollActor spawnedDollActor = _escortActors[num];
			if (spawnedDollActor?.Post != null && spawnedDollActor.Resident != null && spawnedDollActor.Resident.HasWatch && (bool)spawnedDollActor.Root)
			{
				if (num != anchor)
				{
					return false;
				}
				_nextWatch = _rosterSeconds + duration + 1.9f;
				_nextReader = (num + 1) % 4;
				return true;
			}
		}
		return false;
	}

	private MapPost CreatePost(SpawnedDollActor actor)
	{
		Transform transform = actor.Root.transform;
		BridgeEscortSlotDef bridgeEscortSlotDef = Manifest.escortPoints?.Find((BridgeEscortSlotDef x) => x != null && x.slot == actor.Anchor);
		MapPost post = new MapPost
		{
			Focus = ToVec3(bridgeEscortSlotDef?.lookAt, _holoTableLocalCenter + Vector3.up * 0.13f)
		};
		if (!_shaders.ContainsKey("ElmoLounge/RoomGlass"))
		{
			return post;
		}
		if (!_footprint)
		{
			_footprint = new Mesh
			{
				name = "Bridge.Sole"
			};
			_footprint.vertices = new Vector3[4]
			{
				new Vector3(-0.5f, 0f, -0.5f),
				new Vector3(0.5f, 0f, -0.5f),
				new Vector3(0.5f, 0f, 0.5f),
				new Vector3(-0.5f, 0f, 0.5f)
			};
			_footprint.uv = new Vector2[4]
			{
				Vector2.zero,
				Vector2.right,
				Vector2.one,
				Vector2.up
			};
			_footprint.triangles = new int[6] { 0, 2, 1, 0, 3, 2 };
			_footprint.RecalculateNormals();
			_footprint.RecalculateBounds();
			_meshes.Add(_footprint);
			Texture2D tex = AntPattern("CrewSoftContact", (float x, float y) => Mathf.Pow(Mathf.Max(0f, 1f - x * x - y * y), 2.25f));
			Vector3 color = new Vector3(0.003f, 0.012f, 0.018f);
			_heelShade = AntMaterial("CrewContact", tex, color, 0.77f, additive: false, 3003);
			_bodyShade = AntMaterial("CrewCast", tex, color, 0.48f, additive: false, 3002);
		}
		post.Shadow = AntNode("Map crew contact " + (actor.Anchor + 1), StageRoot.transform);
		Vector3 center = transform.localPosition;
		Vector3 vector = transform.localRotation * Vector3.forward;
		int num = 0;
		foreach (Vector3 item in actor.Resident.Footprints())
		{
			Vector3 vector2 = StageRoot.transform.InverseTransformPoint(item);
			post.Contacts[num++] = Add(vector2 + vector * 0.035f, vector, 0.245f, 0.427f, _heelShade);
		}
		Vector3 vector3 = Vector3.ProjectOnPlane(center - ChartOverhead, Vector3.up);
		float num2 = Mathf.Clamp(vector3.magnitude * 0.412f, 0.68f, 1.55f);
		vector3.Normalize();
		Add(center + vector3 * 0.105f, vector3, 0.82f, 0.84f, _bodyShade);
		Add(center + vector3 * (num2 * 0.46f), vector3, 0.91f, num2 * 1.57f, _bodyShade);
		return post;
		Transform Add(Vector3 target, Vector3 dir, float width, float length, Material material)
		{
			target.y = DeckLevel(target, center.y) + 0.004f;
			Transform obj = AntMeshNode("Map shadow", post.Shadow, _footprint, material);
			obj.localPosition = target;
			obj.localRotation = Quaternion.LookRotation(dir, Vector3.up);
			obj.localScale = new Vector3(width, 1f, length);
			return obj;
		}
	}

	private void TickCrew(SpawnedDollActor actor, bool skipSecondary = false, bool halfRateSecondary = false)
	{
		if (actor != null && (bool)actor.Root && actor.Root.activeInHierarchy)
		{
			RestoreGaze(actor.Sight);
			actor.SetResidentSkin(actor.Resident != null && ResidentMotionEnabled && NaturalStandingEnabled);
			actor.StepPose(skipSecondary, halfRateSecondary);
			if (actor.Resident != null && ResidentMotionEnabled && NaturalStandingEnabled)
			{
				actor.Resident.Apply(actor, Time.unscaledDeltaTime);
				FocusPost(actor);
				PlaceStrands(actor);
				TrackShoeShadows(actor);
			}
		}
	}

	private void TrackShoeShadows(SpawnedDollActor actor)
	{
		MapPost post = actor.Post;
		if (post == null || !post.Shadow)
		{
			return;
		}
		Transform transform = actor.Root.transform;
		for (int i = 0; i < 2; i++)
		{
			Transform transform2 = post.Contacts[i];
			Transform transform3 = actor.Resident.Shoe(i);
			Transform transform4 = actor.Resident.Tip(i);
			if ((bool)transform2 && (bool)transform3)
			{
				Vector3 vector = StageRoot.transform.InverseTransformPoint(transform3.position);
				Vector3 vector2 = (transform4 ? StageRoot.transform.InverseTransformVector(transform4.position - transform3.position) : (transform.localRotation * Vector3.forward));
				vector2.y = 0f;
				if (vector2.sqrMagnitude < 2.5E-05f)
				{
					vector2 = transform.localRotation * Vector3.forward;
				}
				vector2.Normalize();
				Vector3 vector3 = vector + vector2 * 0.035f;
				vector3.y = DeckLevel(vector3, transform.localPosition.y) + 0.004f;
				transform2.localPosition = vector3;
				transform2.localRotation = Quaternion.LookRotation(vector2, Vector3.up);
			}
		}
	}

	private void FocusPost(SpawnedDollActor actor)
	{
		AdjutantGaze sight = actor.Sight;
		Vector3 target;
		if (actor.Post != null && sight != null && (bool)sight.Head)
		{
			Transform transform = actor.Root.transform;
			float num = _rosterSeconds + (float)actor.Anchor * 3.121f;
			Vector3 vector = StageRoot.transform.TransformPoint(actor.Post.Focus);
			target = vector + transform.right * (Mathf.Sin(num * 0.91f) * 0.23f + 0.113f * Mathf.Sin(num * 0.387f)) + transform.forward * (Mathf.Sin(num * 0.48f) * 0.21f);
			StandingPose stance = actor.Stance;
			if (stance != null && (bool)stance.Spine)
			{
				stance.Spine.rotation = Quaternion.AngleAxis(3.15f + 0.7f * Mathf.Sin(num * 0.79f), transform.right) * stance.Spine.rotation;
			}
			sight.HeadPose = sight.Head.localRotation;
			if ((bool)sight.Neck)
			{
				sight.NeckPose = sight.Neck.localRotation;
			}
			if ((bool)sight.Left)
			{
				sight.LeftPose = sight.Left.localRotation;
			}
			if ((bool)sight.Right)
			{
				sight.RightPose = sight.Right.localRotation;
			}
			if ((bool)sight.LeftIris)
			{
				sight.LeftPosition = sight.LeftIris.localPosition;
			}
			if ((bool)sight.RightIris)
			{
				sight.RightPosition = sight.RightIris.localPosition;
			}
			sight.Applied = true;
			Vector3 fromDirection = ((sight.HeadAxis.sqrMagnitude > 0.88f) ? sight.Head.TransformDirection(sight.HeadAxis) : transform.forward);
			Vector3 vector2 = (((bool)sight.Left && (bool)sight.Right) ? ((sight.Left.position + sight.Right.position) * 0.5f) : sight.Head.position);
			Quaternion to = Quaternion.FromToRotation(fromDirection, target - vector2);
			Quaternion b = Quaternion.RotateTowards(Quaternion.identity, to, 42f);
			float num2 = (actor.Resident.InWatch ? 0.56f : 0.81f);
			if ((bool)sight.Neck)
			{
				sight.Neck.rotation = Quaternion.Slerp(Quaternion.identity, b, 0.3f * num2) * sight.Neck.rotation;
			}
			sight.Head.rotation = Quaternion.Slerp(Quaternion.identity, b, sight.Neck ? (0.7f * num2) : num2) * sight.Head.rotation;
			Eye(sight.Left, sight.LeftAxis, sight.LeftIris, sight.LeftPose, sight.LeftRadius);
			Eye(sight.Right, sight.RightAxis, sight.RightIris, sight.RightPose, sight.RightRadius);
		}
		void Eye(Transform eye, Vector3 axis, Transform iris, Quaternion rest, float radius)
		{
			if ((bool)eye && !(axis.sqrMagnitude < 0.8f))
			{
				Quaternion to2 = Quaternion.FromToRotation(eye.TransformDirection(axis), target - eye.position);
				eye.rotation = Quaternion.RotateTowards(Quaternion.identity, to2, 15f) * eye.rotation;
				if ((bool)iris)
				{
					ProjectIris(eye, iris, rest, radius);
				}
			}
		}
	}

	private void FitMapKey(object env)
	{
		if (!DockLightingEnabled)
		{
			return;
		}
		object value = _subjectAnchor.GetValue(env);
		SpawnedDollActor[] escortActors = _escortActors;
		foreach (SpawnedDollActor spawnedDollActor in escortActors)
		{
			if (spawnedDollActor?.Post != null && (bool)spawnedDollActor.Root && spawnedDollActor.Root.activeInHierarchy && value == spawnedDollActor.RigInstance)
			{
				Transform transform = spawnedDollActor.Root.transform;
				Vector3 vector = (spawnedDollActor.Sight?.Head ? spawnedDollActor.Sight.Head.position : (transform.position + Vector3.up * 1.45f));
				Vector3 normalized = (StageRoot.transform.TransformPoint(ChartOverhead) - vector).normalized;
				Quaternion arg = Quaternion.LookRotation(Vector3.ProjectOnPlane(transform.position - StageCamera.transform.position, Vector3.up), Vector3.up);
				SphericalHarmonicsL2 sphericalHarmonicsL = _rotateLight(SoftRoom, arg);
				for (int j = 0; j < 9; j++)
				{
					sphericalHarmonicsL[0, j] *= 0.51f;
					sphericalHarmonicsL[1, j] *= 0.61f;
					sphericalHarmonicsL[2, j] *= 0.69f;
				}
				Color color = new Color(0.56f, 0.735f, 0.837f, 0.81f);
				_sunDir.SetValue(env, normalized);
				_shadowDir.SetValue(env, normalized);
				_sunColor.SetValue(env, color);
				_keyColor.SetValue(env, color);
				_coefficients.SetValue(env, sphericalHarmonicsL);
				_decode.SetValue(env, new Vector4(0.4f, 1f, 0f, 0f));
				spawnedDollActor.Post.LightSubject = env;
				spawnedDollActor.Post.KeyBound = true;
				break;
			}
		}
	}

	private bool FitMapLamp(object layer, object env)
	{
		SpawnedDollActor[] escortActors = _escortActors;
		foreach (SpawnedDollActor spawnedDollActor in escortActors)
		{
			if (spawnedDollActor?.Post != null && spawnedDollActor.Post.LightSubject == env && (bool)spawnedDollActor.Root && spawnedDollActor.Root.activeInHierarchy)
			{
				Vector3 localPosition = spawnedDollActor.Root.transform.localPosition;
				Vector3 position = new Vector3(Mathf.Clamp(localPosition.x, -16.45f, -12.27f), -0.074f, Mathf.Clamp(localPosition.z, -0.9f, 0.9f));
				position = StageRoot.transform.TransformPoint(position);
				((Vector4[])_lampPos.GetValue(layer))[0] = new Vector4(position.x, position.y, position.z, 1f);
				((Vector4[])_lampColor.GetValue(layer))[0] = new Vector4(0.073f, 0.794f, 1.054f, 1f);
				((Vector4[])_lampCone.GetValue(layer))[0] = new Vector4(0.108f, 1.64f, 0f, 1f);
				Vector4[] array = (Vector4[])_lampAxis.GetValue(layer);
				array[0] = (array[4] = (array[8] = Vector4.zero));
				((Light[])_chosen.GetValue(layer))[0] = null;
				spawnedDollActor.Post.LampBound = true;
				return true;
			}
		}
		return false;
	}

	private void BuildDinergate(Transform roomRoot)
	{
		if (_antBody != null || roomRoot == null)
		{
			return;
		}
		Transform transform = roomRoot.Find("BR_Dinergate_2F_Companion");
		MeshFilter meshFilter = ((transform != null) ? transform.GetComponent<MeshFilter>() : null);
		MeshRenderer meshRenderer = ((transform != null) ? transform.GetComponent<MeshRenderer>() : null);
		Transform transform2 = roomRoot.Find("BR_DinerHud_0415_ImgRound2");
		if (meshFilter == null || meshFilter.sharedMesh == null || meshRenderer == null || transform2 == null || !_shaders.ContainsKey("ElmoLounge/RoomGlass") || !_shaders.ContainsKey("ElmoLounge/RoomAdditive"))
		{
			_log?.LogWarning("[Bridge] Dinergate pose or eye material missing. Keeping the packaged scene.");
			return;
		}
		_antBody = transform;
		_antEye = transform2;
		BridgePoseDef companionPoint = Manifest.companionPoint;
		if (companionPoint != null && companionPoint.pos?.Length >= 3)
		{
			float[] rot = Manifest.companionPoint.rot;
			if (rot != null && rot.Length >= 4)
			{
				Quaternion normalized = ToQuat(Manifest.companionPoint.rot, AntRest).normalized;
				_antMotionBasis = normalized * Quaternion.Inverse(AntRest);
				AntRest = normalized;
				AntOrigin = ToVec3(Manifest.companionPoint.pos, AntOrigin) - _antMotionBasis * new Vector3(0f, -0.0017f, 0f);
			}
		}
		_antPivot16x9 = AntOrigin + AntRest * (Vector3.up * 0.0777467f);
		_antFacing16x9 = AntRest;
		_antDrift16x9 = _antMotionBasis;
		for (int num = roomRoot.childCount - 1; num >= 0; num--)
		{
			Transform child = roomRoot.GetChild(num);
			if (child.name.StartsWith("BR_DinerHud_", StringComparison.Ordinal))
			{
				child.SetParent(transform, worldPositionStays: true);
				MeshRenderer component = child.GetComponent<MeshRenderer>();
				if (!(component == null) && !(component.sharedMaterial == null))
				{
					bool flag = child.name.EndsWith("ImgRound1", StringComparison.Ordinal);
					bool flag2 = child.name.EndsWith("ImgRound3", StringComparison.Ordinal);
					Texture texture = component.sharedMaterial.GetTexture(BaseMapId);
					component.sharedMaterial = AntMaterial(child.name, texture, new Vector3(0.8f, 0.88f, 0.88f), flag ? 0.155f : (flag2 ? 0.425f : 0.47f), additive: false, flag2 ? 3032 : 3030);
					if (flag2)
					{
						_antRing = child;
						_antRingBase = child.localRotation;
						child.localPosition += new Vector3(0f, 0.0037f, 0.0084f);
					}
				}
			}
			else if (child.name == "BR_Dinergate_Underglow" || child.name == "BR_Dinergate_RedAlertHalo")
			{
				child.gameObject.SetActive(value: false);
			}
		}
		transform.localScale = Vector3.one * 0.239f;
		transform.localPosition = AntOrigin;
		transform.localRotation = AntRest;
		meshRenderer.shadowCastingMode = ShadowCastingMode.On;
		meshRenderer.receiveShadows = true;
		meshRenderer.sharedMaterial.SetVector(RmoTexStId, new Vector4(0.16f, 0.19f, 0.21f, 0f));
		meshRenderer.sharedMaterial.SetFloat(EmissiveIntensityId, 0.74f);
		if (_shaders.TryGetValue("ElmoLounge/BridgeAntMetal", out var value) && value != null && value.isSupported)
		{
			Material sharedMaterial = meshRenderer.sharedMaterial;
			Material material = new Material(value)
			{
				name = "Dinergate.Coating",
				renderQueue = 2000
			};
			_materials.Add(material);
			material.SetTexture(BaseMapId, sharedMaterial.GetTexture(BaseMapId));
			material.SetTexture(BumpMapId, sharedMaterial.GetTexture(BumpMapId));
			material.SetTexture(RampMapId, sharedMaterial.GetTexture(RampMapId));
			material.SetVector(BaseMapStId, sharedMaterial.GetVector(BaseMapStId));
			Cubemap orLoadCubemap = GetOrLoadCubemap("ReflectionProbe-0_gainewCH.rawcube");
			if (orLoadCubemap != null)
			{
				material.SetTexture("_SourceReflection", orLoadCubemap);
			}
			material.SetVector(BaseColorId, new Vector4(0.956f, 0.927f, 0.921f, 1f));
			material.SetFloat(ConcealLerpId, 0f);
			meshRenderer.sharedMaterial = material;
		}
		Mesh sharedMesh = transform2.GetComponent<MeshFilter>().sharedMesh;
		Vector3 color = new Vector3(0.1f, 0.8f, 0.84f);
		Vector3 color2 = new Vector3(0.01f, 0.68f, 0.74f);
		Texture2D tex = AntPattern("soft", (float x, float y) => Mathf.Pow(Mathf.Max(0f, 1f - x * x - y * y), 5.2f));
		Texture2D tex2 = AntPattern("core", (float x, float y) => Mathf.Clamp01((0.77f - x * x - y * y) * 10f));
		Texture2D tex3 = AntPattern("lift", delegate(float x, float y)
		{
			float num2 = Mathf.Sqrt(x * x + y * y);
			return Mathf.Clamp01(1f - Mathf.Abs(num2 - 0.86f) * 12f) + 0.055f * Mathf.Clamp01((0.87f - num2) * 8f);
		});
		Texture2D tex4 = AntPattern("notice", delegate(float x, float y)
		{
			x -= 0.252f * y;
			float a = Mathf.Min(0.212f + 0.078f * y - Mathf.Abs(x), Mathf.Min(y + 0.15f, 0.81f - y));
			float b = Mathf.Min(0.19f - Mathf.Abs(x), 0.145f - Mathf.Abs(y + 0.57f));
			float num2 = 0.021f - Mathf.Abs(Mathf.Sqrt(0.63f * x * x + y * y) - 0.57f);
			return Mathf.Max(Mathf.Clamp01(0.5f + 45f * Mathf.Max(a, b)), (Mathf.Abs(x) > 0.31f) ? (0.37f * Mathf.Clamp01(0.5f + 42f * num2)) : 0f);
		});
		Texture2D tex5 = AntPattern("axial", delegate(float x, float y)
		{
			float num2 = (y + 1f) * 0.5f;
			return Mathf.Pow(Mathf.Clamp01(1f - x * x), 1.65f) * Mathf.Clamp01(num2 * 20f) * Mathf.Pow(1f - num2, 1.5f);
		});
		AntCard("OpticCore", transform2, sharedMesh, tex2, new Vector3(0.62f, 0.7f, 0.7f), 0.36f, new Vector3(0f, 0.038f, 0.115f), 0.187f, 0.187f, 3031);
		_antSmallGlow = AntCard("OpticNear", transform2, sharedMesh, tex, new Vector3(0.22f, 0.74f, 0.76f), 0.43f, new Vector3(0.06f, 0f, 0.06f), 3.02f, 2.06f, 3033);
		_antWideGlow = AntCard("OpticWide", transform2, sharedMesh, tex, color2, 0.175f, new Vector3(0.1f, 0.08f, 0.58f), 4.5f, 4.6f, 3034);
		_antAlert = AntNode("Dinergate.Notice", transform);
		_antAlert.localPosition = new Vector3(0.249276f, 0.472442f, -0.140163f);
		_antHaloMat = AntCard("NoticeHalo", _antAlert, sharedMesh, tex, new Vector3(1f, 0.19f, 0.072f), 0.44f, Vector3.zero, 0.42f, 0.31f, 3026).GetComponent<MeshRenderer>().sharedMaterial;
		_antMarkMat = AntMaterial("NoticeIcon", tex4, new Vector3(0.95f, 0.68f, 0.61f), 0.69f, additive: false, 3027);
		Transform obj = AntMeshNode("NoticeMark", _antAlert, sharedMesh, _antMarkMat);
		obj.localScale = new Vector3(0.093f, 0.09f, 1f);
		obj.localPosition = Vector3.back * 0.002f;
		Transform transform3 = AntNode("Dinergate.Lift", transform);
		transform3.localPosition = new Vector3(0.002f, 0.057f, -0.06f);
		_antPlume = AntCard("Plume", transform3, sharedMesh, tex, color, 0.93f, Vector3.zero, 0.55f, 0.403f, 3024);
		_antLiftMat = _antPlume.GetComponent<MeshRenderer>().sharedMaterial;
		_antCore = AntCard("HotCore", transform3, sharedMesh, tex, new Vector3(1.09f, 1.57f, 1.66f), 1f, Vector3.up * 0.004f, 0.291f, 0.168f, 3037);
		_antHotMat = _antCore.GetComponent<MeshRenderer>().sharedMaterial;
		_antLift = AntCard("Pulse", transform3, sharedMesh, tex3, new Vector3(0.62f, 1.3f, 1.42f), 0.97f, Vector3.zero, 0.255f, 0.255f, 3038);
		_antPulseMat = _antLift.GetComponent<MeshRenderer>().sharedMaterial;
		_antIdleColor = new Vector3(0.006f, 0.5f, 0.54f);
		_antIdleBeam = AntMaterial("OpticScatter", tex5, _antIdleColor, 0.21f, additive: true, 3022);
		AntMeshNode("Emitter", transform2, AntFan(4, 0.493f, 0.191f), _antIdleBeam);
		BuildAntMechanism(meshFilter);
		LoadOpticClip();
		BuildAntDeckShadow(roomRoot, sharedMesh);
		TickDinergate();
		_log?.LogInfo("[Bridge] Dinergate attached to 16834 eye alignment. Moving joints = " + _antLegs.Count);
	}

	private static Transform AntNode(string name, Transform parent)
	{
		GameObject obj = new GameObject(name);
		obj.layer = 28;
		obj.transform.SetParent(parent, worldPositionStays: false);
		return obj.transform;
	}

	private static Transform AntMeshNode(string name, Transform parent, Mesh mesh, Material mat)
	{
		Transform obj = AntNode(name, parent);
		obj.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
		MeshRenderer meshRenderer = obj.gameObject.AddComponent<MeshRenderer>();
		meshRenderer.sharedMaterial = mat;
		meshRenderer.receiveShadows = false;
		meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
		meshRenderer.lightProbeUsage = LightProbeUsage.Off;
		meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
		return obj;
	}

	private Transform AntCard(string name, Transform parent, Mesh quad, Texture tex, Vector3 color, float opacity, Vector3 position, float width, float height, int queue)
	{
		Transform obj = AntMeshNode(name, parent, quad, AntMaterial(name, tex, color, opacity, additive: true, queue));
		obj.localPosition = position;
		obj.localScale = new Vector3(width, height, 1f);
		return obj;
	}

	private Texture2D AntPattern(string name, Func<float, float, float> opacity)
	{
		Texture2D texture2D = new Texture2D(128, 128, TextureFormat.RGBA32, mipChain: true, linear: true)
		{
			name = "Dinergate." + name,
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Trilinear
		};
		Color32[] array = new Color32[16384];
		for (int i = 0; i < 128; i++)
		{
			for (int j = 0; j < 128; j++)
			{
				array[i * 128 + j] = new Color32(byte.MaxValue, byte.MaxValue, byte.MaxValue, (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(opacity(2f * ((float)j + 0.5f) / 128f - 1f, 2f * ((float)i + 0.5f) / 128f - 1f))));
			}
		}
		texture2D.SetPixels32(array);
		texture2D.Apply(updateMipmaps: true, makeNoLongerReadable: true);
		_textures[texture2D.name] = texture2D;
		return texture2D;
	}

	private static void AntTint(Material m, Vector3 rgb, float a)
	{
		m.SetVector(BaseColorId, new Vector4(rgb.x, rgb.y, rgb.z, a));
	}

	private Material AntMaterial(string name, Texture tex, Vector3 color, float opacity, bool additive, int queue)
	{
		Shader shader = _shaders[(queue < 2500) ? "ElmoLounge/RoomBakedGI" : (additive ? "ElmoLounge/RoomAdditive" : "ElmoLounge/RoomGlass")];
		if (queue >= 3020 && _shaders.TryGetValue(additive ? "ElmoLounge/BridgeAntLight" : "ElmoLounge/BridgeAntLens", out var value) && value != null && value.isSupported)
		{
			shader = value;
		}
		Material material = new Material(shader)
		{
			name = "Dinergate." + name,
			renderQueue = queue
		};
		_materials.Add(material);
		material.SetTexture(BaseMapId, (tex != null) ? tex : _whiteTex);
		material.SetTexture(BumpMapId, _flatBumpTex);
		material.SetTexture(RmoTexId, _whiteTex);
		material.SetTexture(DissolveTexId, _whiteTex);
		material.SetTexture(RampMapId, _whiteTex);
		material.SetVector(BaseMapStId, new Vector4(1f, 1f, 0f, 0f));
		material.SetVector(BumpMapStId, new Vector4(0f, 0f, 2f, 0f));
		material.SetVector(RmoTexStId, new Vector4(1f, 1f, 0f, 0f));
		material.SetVector(DissolveTexStId, Vector4.zero);
		material.SetFloat(UseRampMapId, 0f);
		material.SetFloat(ConcealLerpId, 0f);
		material.SetFloat(EmissiveIntensityId, 1.36f);
		AntTint(material, color, opacity);
		return material;
	}

	private Mesh AntFan(int count, float length, float width)
	{
		Vector3[] array = new Vector3[count * 4];
		Vector2[] array2 = new Vector2[array.Length];
		int[] array3 = new int[count * 6];
		for (int i = 0; i < count; i++)
		{
			float f = MathF.PI * (0.5f + ((float)i - 1.5f) * 0.12f);
			Vector3 vector = new Vector3(Mathf.Cos(f), Mathf.Sin(f), 0f);
			Vector3 vector2 = new Vector3(0.027f, 0.025f + ((float)i - 1.5f) * 0.055f, 1f);
			Vector3 vector3 = vector * width;
			Vector3 vector4 = Vector3.forward * 0.004f;
			int num = 4 * i;
			array[num] = (vector4 - vector3 * 0.096f) / 0.04445f;
			array[num + 1] = (vector4 + vector3 * 0.096f) / 0.04445f;
			array[num + 2] = (vector2 * length - vector3) / 0.04445f;
			array[num + 3] = (vector2 * length + vector3) / 0.04445f;
			array2[num] = Vector2.zero;
			array2[num + 1] = Vector2.right;
			array2[num + 2] = Vector2.up;
			array2[num + 3] = Vector2.one;
			int num2 = i * 6;
			array3[num2] = num;
			array3[num2 + 1] = num + 2;
			array3[num2 + 2] = num + 1;
			array3[num2 + 3] = num + 1;
			array3[num2 + 4] = num + 2;
			array3[num2 + 5] = num + 3;
		}
		Mesh mesh = new Mesh
		{
			name = "Dinergate.Ribbons",
			vertices = array,
			uv = array2,
			triangles = array3
		};
		mesh.RecalculateNormals();
		mesh.RecalculateBounds();
		_meshes.Add(mesh);
		return mesh;
	}

	private void BuildAntMechanism(MeshFilter filter)
	{
		Mesh sharedMesh = filter.sharedMesh;
		if (!sharedMesh.isReadable || sharedMesh.subMeshCount != 1)
		{
			return;
		}
		_antBindVertices = sharedMesh.vertices;
		_antBindNormals = sharedMesh.normals;
		if (_antBindNormals.Length != _antBindVertices.Length)
		{
			return;
		}
		int[] triangles = sharedMesh.triangles;
		int[] parent = new int[_antBindVertices.Length];
		Dictionary<Vector3Int, int> dictionary = new Dictionary<Vector3Int, int>();
		for (int i = 0; i < parent.Length; i++)
		{
			Vector3Int key = Vector3Int.RoundToInt(_antBindVertices[i] * 10000f);
			if (!dictionary.TryGetValue(key, out var value))
			{
				value = (dictionary[key] = i);
			}
			parent[i] = value;
		}
		for (int j = 0; j < triangles.Length; j += 3)
		{
			int num2 = Root(triangles[j]);
			parent[Root(triangles[j + 1])] = num2;
			parent[Root(triangles[j + 2])] = num2;
		}
		Dictionary<int, List<int>> dictionary2 = new Dictionary<int, List<int>>();
		for (int k = 0; k < parent.Length; k++)
		{
			int key2 = Root(k);
			if (!dictionary2.TryGetValue(key2, out var value2))
			{
				value2 = (dictionary2[key2] = new List<int>());
			}
			value2.Add(k);
		}
		foreach (List<int> value3 in dictionary2.Values)
		{
			Bounds bounds = new Bounds(_antBindVertices[value3[0]], Vector3.zero);
			foreach (int item in value3)
			{
				bounds.Encapsulate(_antBindVertices[item]);
			}
			if (bounds.min.y > 0.44f && bounds.max.y < 0.54f && bounds.min.z > 0.15f && bounds.size.x > 0.1f && bounds.size.y > 0.05f)
			{
				_antVisor.Add(new AntLeg
				{
					Indices = value3.ToArray(),
					Pivot = bounds.center,
					Sign = Mathf.Sign(bounds.center.x)
				});
			}
			else if (bounds.max.y > 0.6f && bounds.min.y > 0.49f && Mathf.Abs(bounds.center.x) > 0.11f)
			{
				float num3 = Mathf.Sign(bounds.center.x);
				_antAntennae.Add(new AntLeg
				{
					Indices = value3.ToArray(),
					Pivot = new Vector3(num3 * 0.128f, 0.519f, 0.07f),
					Sign = num3
				});
			}
			else if (!(bounds.min.y > 0.08f) && !(bounds.size.y < 0.16f) && !(bounds.size.x > 0.06f) && !(Mathf.Abs(bounds.center.x) < 0.11f))
			{
				bool flag = bounds.center.z > 0f;
				_antLegs.Add(new AntLeg
				{
					Indices = value3.ToArray(),
					Pivot = new Vector3(bounds.center.x, flag ? 0.21f : 0.243f, flag ? 0.137f : (-0.178f)),
					Sign = (flag ? (-1f) : 1f)
				});
			}
		}
		_antVertices = sharedMesh.vertices;
		_antNormals = sharedMesh.normals;
		_antRimVertices = sharedMesh.vertices;
		_antTangents = sharedMesh.tangents;
		_antRestTangents = sharedMesh.tangents;
		_antRestRimNormal = new Vector3[parent.Length];
		_antRimNormal = new Vector3[parent.Length];
		for (int l = 0; l < parent.Length; l++)
		{
			_antRimNormal[dictionary[Vector3Int.RoundToInt(_antBindVertices[l] * 10000f)]] += _antBindNormals[l];
		}
		for (int m = 0; m < parent.Length; m++)
		{
			_antRestRimNormal[m] = _antRimNormal[dictionary[Vector3Int.RoundToInt(_antBindVertices[m] * 10000f)]].normalized;
		}
		Array.Copy(_antRestRimNormal, _antRimNormal, parent.Length);
		_antPose = UnityEngine.Object.Instantiate(sharedMesh);
		_antPose.MarkDynamic();
		_meshes.Add(_antPose);
		filter.sharedMesh = _antPose;
		_antRim = UnityEngine.Object.Instantiate(sharedMesh);
		_antRim.MarkDynamic();
		_meshes.Add(_antRim);
		for (int n = 0; n < triangles.Length; n += 3)
		{
			int num4 = triangles[n];
			triangles[n] = triangles[n + 2];
			triangles[n + 2] = num4;
		}
		_antRim.triangles = triangles;
		AntMeshNode("Dinergate.Outline", _antBody, _antRim, AntMaterial("Contour", _whiteTex, new Vector3(0.072f, 0.085f, 0.096f), 1f, additive: false, 2010));
		int Root(int num5)
		{
			while (parent[num5] != num5)
			{
				parent[num5] = parent[parent[num5]];
				num5 = parent[num5];
			}
			return num5;
		}
	}

	private void SetAntJoint(AntLeg leg, Quaternion rotation)
	{
		int[] indices = leg.Indices;
		foreach (int num in indices)
		{
			_antVertices[num] = leg.Pivot + rotation * (_antBindVertices[num] - leg.Pivot);
			_antNormals[num] = rotation * _antBindNormals[num];
			_antRimNormal[num] = rotation * _antRestRimNormal[num];
			if (num < _antTangents.Length)
			{
				Vector4 vector = _antRestTangents[num];
				Vector3 vector2 = rotation * new Vector3(vector.x, vector.y, vector.z);
				_antTangents[num] = new Vector4(vector2.x, vector2.y, vector2.z, vector.w);
			}
		}
	}

	private void PoseAntLegs(float phase, float gesture)
	{
		if (_antPose == null)
		{
			return;
		}
		foreach (AntLeg antLeg in _antLegs)
		{
			float num = Mathf.Sign(antLeg.Pivot.x);
			float num2 = ((antLeg.Sign < 0f) ? ((num > 0f) ? 18f : (-31f)) : ((num > 0f) ? (-18f) : 7f));
			float num3 = 2f * Mathf.Sin(phase + num * 0.4f + antLeg.Sign) + 14f * gesture;
			float num4 = ((antLeg.Sign < 0f && num > 0f) ? 3.5f : 0f);
			SetAntJoint(antLeg, Quaternion.Euler(num2 + antLeg.Sign * num3, 0f, num4 + num * 4f * gesture));
		}
		float num5 = 0.0205f + 0.002f * Mathf.Sin(phase) - 0.006f * gesture;
		foreach (AntLeg item in _antVisor)
		{
			Vector3 vector = new Vector3(0f, 0f - num5, 0.007f);
			int[] indices = item.Indices;
			foreach (int num6 in indices)
			{
				_antVertices[num6] = _antBindVertices[num6] + vector;
			}
		}
		foreach (AntLeg item2 in _antAntennae)
		{
			SetAntJoint(item2, Quaternion.Euler(-3f + 2f * Mathf.Sin(phase + 0.2f * item2.Sign), 0f, item2.Sign * (4f + 11f * gesture + 0.9f * Mathf.Sin(phase * 2f))));
		}
		UploadAntSkin();
	}

	private void UploadAntSkin()
	{
		for (int i = 0; i < _antVertices.Length; i++)
		{
			_antRimVertices[i] = _antVertices[i] + 0.0031f * _antRimNormal[i];
		}
		_antPose.vertices = _antVertices;
		_antPose.normals = _antNormals;
		if (_antTangents.Length == _antVertices.Length)
		{
			_antPose.tangents = _antTangents;
		}
		_antRim.vertices = _antRimVertices;
	}

	private void BuildAntDeckShadow(Transform room, Mesh quad)
	{
		if (_antPose == null)
		{
			return;
		}
		Vector3 vector = new Vector3(MainLightDirVec.x, MainLightDirVec.y, MainLightDirVec.z);
		if (vector.y < 0.2f)
		{
			return;
		}
		_antShadowDirection = vector / vector.y;
		Vector2[] array = new Vector2[_antBindVertices.Length];
		for (int i = 0; i < array.Length; i++)
		{
			Vector3 vector2 = AntRest * ((_antBindVertices[i] - Vector3.up * 0.3253f) * 0.239f);
			vector2 -= _antShadowDirection * vector2.y;
			array[i] = new Vector2(vector2.x, 0f - vector2.z) * 278.26086f + new Vector2(64f, 64f);
		}
		float[] mask = new float[16384];
		int[] triangles = _antPose.triangles;
		for (int j = 0; j < triangles.Length; j += 3)
		{
			Vector2 vector3 = array[triangles[j]];
			Vector2 vector4 = array[triangles[j + 1]];
			Vector2 vector5 = array[triangles[j + 2]];
			Vector2 vector6 = Vector2.Min(vector3, Vector2.Min(vector4, vector5));
			Vector2 vector7 = Vector2.Max(vector3, Vector2.Max(vector4, vector5));
			Vector2 vector8 = vector4 - vector3;
			Vector2 vector9 = vector5 - vector3;
			float num = vector8.x * vector9.y - vector8.y * vector9.x;
			if (Mathf.Abs(num) < 0.01f)
			{
				continue;
			}
			for (int k = Mathf.Max(0, (int)vector6.y); (float)k <= vector7.y && k < 128; k++)
			{
				for (int l = Mathf.Max(0, (int)vector6.x); (float)l <= vector7.x && l < 128; l++)
				{
					Vector2 vector10 = new Vector2((float)l + 0.5f, (float)k + 0.5f) - vector3;
					float num2 = (vector10.x * vector9.y - vector10.y * vector9.x) / num;
					float num3 = (vector8.x * vector10.y - vector8.y * vector10.x) / num;
					if (num2 >= 0f && num3 >= 0f && num2 + num3 <= 1f)
					{
						mask[k * 128 + l] = 1f;
					}
				}
			}
		}
		float[] array2 = new float[mask.Length];
		for (int m = 0; m < 4; m++)
		{
			int num4 = ((m % 2 == 0) ? 1 : 128);
			for (int n = 384; n < mask.Length - 384; n++)
			{
				array2[n] = (mask[n] * 4f + 2f * (mask[n - num4] + mask[n + num4]) + mask[n - 2 * num4] + mask[n + 2 * num4]) * 0.1f;
			}
			float[] array3 = mask;
			mask = array2;
			array2 = array3;
		}
		Texture2D tex = AntPattern("SunShadow", (float x, float y) => mask[(int)((y + 1f) * 0.5f * 128f) * 128 + (int)((x + 1f) * 0.5f * 128f)]);
		_antShadow = AntMeshNode("Dinergate.DeckShadow", room, quad, AntMaterial("DeckShadow", tex, new Vector3(0.012f, 0.019f, 0.03f), 0.36f, additive: false, 3001));
		_antShadow.localScale = new Vector3(0.46f, 0.46f, 1f);
		_antShadow.localRotation = Quaternion.Euler(-90f, 0f, 0f);
	}

	private static Vector4 AntMotion(float time)
	{
		int i = 0;
		int num;
		for (num = AntFlight.Length - 1; i < num - 1 && AntFlight[i + 1].x < time; i++)
		{
		}
		Vector4 vector = AntFlight[i];
		Vector4 vector2 = AntFlight[i + 1];
		Vector4 vector3 = AntFlight[(i == 0) ? (num - 1) : (i - 1)];
		Vector4 vector4 = AntFlight[(i + 1 == num) ? 1 : (i + 2)];
		if (i == 0)
		{
			vector3.x -= 6.4166374f;
		}
		if (i + 1 == num)
		{
			vector4.x += 6.4166374f;
		}
		float num2 = vector2.x - vector.x;
		float num3 = Mathf.Clamp01((time - vector.x) / num2);
		Vector4 vector5 = (vector2 - vector3) * (num2 / (vector2.x - vector3.x));
		Vector4 vector6 = (vector4 - vector) * (num2 / (vector4.x - vector.x));
		return Vector4.LerpUnclamped(vector, vector2, num3 * num3 * (3f - 2f * num3)) + num3 * (1f - num3) * ((1f - num3) * vector5 - num3 * vector6);
	}

	private void FitProjector(float aspect)
	{
		if (!(aspect <= 0f) && !(Mathf.Abs(aspect - _antAspect) < 0.0001f))
		{
			_antAspect = aspect;
			Vector3 vector = _bridgeCamLocalRot * Vector3.right;
			Vector3 vector2 = _antPivot16x9 - _bridgeCamLocalPos;
			Vector3 vector3 = vector * (Vector3.Dot(vector2, vector) * (aspect * 0.5625f - 1f));
			Quaternion quaternion = Quaternion.FromToRotation(vector2, vector2 + vector3);
			AntRest = quaternion * _antFacing16x9;
			_antMotionBasis = quaternion * _antDrift16x9;
			AntOrigin = _antPivot16x9 + vector3 - AntRest * (Vector3.up * 0.0777467f);
		}
	}

	private void TickDinergate()
	{
		if (_antBody == null || StageCamera == null || _antLift == null)
		{
			return;
		}
		bool flag = HoloFlightProgress < 0.35f;
		if (_antBody.gameObject.activeSelf != flag)
		{
			_antBody.gameObject.SetActive(flag);
		}
		if (_antShadow != null && _antShadow.gameObject.activeSelf != flag)
		{
			_antShadow.gameObject.SetActive(flag);
		}
		if (!flag)
		{
			return;
		}
		FitProjector(StageCamera.aspect);
		_antClock = Mathf.Repeat(_antClock + Mathf.Min(0.08f, Time.unscaledDeltaTime), 12.833275f);
		float num = _antClock * 0.4896011f;
		Vector3 vector = Vector3.up * 0.0777467f;
		if (_optic != null)
		{
			MoveCompanion(Mathf.Min(0.08f, Time.unscaledDeltaTime));
		}
		else
		{
			Vector4 vector2 = AntMotion(Mathf.Repeat(_antClock, 6.4166374f));
			float num2 = Mathf.Clamp01(vector2.z / 30f);
			float num3 = Mathf.Clamp01((Mathf.Abs(vector2.w) - 4f) / 14f);
			Vector3 vector3 = new Vector3(Mathf.Min(0f, vector2.w * 0.16f), vector2.y, vector2.z) * 0.001f;
			Vector3 antOrigin = AntOrigin;
			Quaternion antRest = AntRest;
			Quaternion quaternion = Quaternion.Euler(vector2.w, (0f - num2) * 2f - num3 * 1.2f, (0f - num2) * 1.7f + 0.78f * Mathf.Sin(num * 7f));
			_antBody.localRotation = antRest * quaternion;
			Vector3 vector4 = antOrigin + _antMotionBasis * vector3 + antRest * vector - _antBody.localRotation * vector;
			Vector3 vector5 = _antEye.localPosition * 0.239f;
			Vector3 vector6 = antOrigin + _antMotionBasis * (Vector3.down * 0.0017f) + antRest * vector5;
			Vector3 vector7 = _bridgeCamLocalRot * Vector3.up;
			float num4 = Vector3.Dot(vector4 + _antBody.localRotation * vector5 - vector6, vector7) - 0.011f;
			if (num4 > 0f)
			{
				vector4 -= vector7 * (num4 - 0.006f * (1f - Mathf.Exp((0f - num4) / 0.006f)));
			}
			_antBody.localPosition = vector4;
			PoseAntLegs(num * 8f, num3);
		}
		Quaternion rotation = StageCamera.transform.rotation;
		_antAlert.rotation = rotation;
		_antAlert.localPosition = new Vector3(0.249276f, 0.472442f + 0.004f * Mathf.Sin(num * 6f), -0.140163f);
		if (_antRing != null)
		{
			_antRing.localRotation = _antRingBase * Quaternion.Euler(0f, 0f, num * 57.29578f * 5f);
		}
		_antSmallGlow.localScale = new Vector3(3.02f, 2.06f, 1f) * (1f + 0.036f * Mathf.Sin(num * 12f));
		_antWideGlow.localScale = new Vector3(4.5f, 4.6f, 1f);
		float num5 = 0.94f + 0.06f * Mathf.Sin(num * 12f);
		AntTint(_antMarkMat, new Vector3(0.97f, 0.72f, 0.67f), 0.84f * num5);
		AntTint(_antHaloMat, new Vector3(1f, 0.17f, 0.07f), 0.45f * num5);
		float num6 = Mathf.Repeat(num * 18f / (MathF.PI * 2f), 1f);
		_antLift.localPosition = Vector3.up * (0.028f - 0.093f * num6);
		_antLift.localScale = Vector3.one * (0.201f + 0.085f * num6);
		_antLift.localRotation = Quaternion.Euler(90f, 0f, 0f);
		AntTint(_antPulseMat, new Vector3(0.62f, 1.3f, 1.42f), Mathf.Sin(num6 * MathF.PI) * 1.04f);
		_antPlume.rotation = rotation;
		_antCore.rotation = rotation;
		AntTint(_antLiftMat, new Vector3(0.075f, 0.85f, 0.9f), 0.64f + 0.055f * Mathf.Sin(num * 18f));
		AntTint(_antHotMat, new Vector3(1.09f, 1.57f, 1.66f), 0.655f + 0.051f * Mathf.Sin(num * 18f + 0.32f));
		float num7 = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.075f, 0.214f, HoloFlightProgress));
		AntTint(_antIdleBeam, _antIdleColor, num7 * (0.16f + 0.024f * Mathf.Sin(num * 9f)));
		if (_antShadow != null)
		{
			Vector3 vector8 = _antBody.localPosition + _antBody.localRotation * vector;
			_antShadow.localPosition = vector8 - _antShadowDirection * (vector8.y - 0.7032f);
		}
	}

	public Vector2 DinergateEyeViewport()
	{
		if (_antEye == null || StageCamera == null || !_antEye.gameObject.activeInHierarchy)
		{
			return new Vector2(-1f, -1f);
		}
		Vector3 vector = StageCamera.WorldToViewportPoint(_antEye.position);
		if (!(vector.z > StageCamera.nearClipPlane))
		{
			return new Vector2(-1f, -1f);
		}
		return new Vector2(vector.x, vector.y);
	}

	private void BuildDockFittings()
	{
		List<Vector3> pos;
		List<Vector2> uv;
		List<Vector2> flags;
		List<Color> colors;
		List<int> indices;
		if (_shaders.TryGetValue("ElmoLounge/BridgeFittings", out var value) && !(value == null) && value.isSupported)
		{
			pos = new List<Vector3>();
			uv = new List<Vector2>();
			flags = new List<Vector2>();
			colors = new List<Color>();
			indices = new List<int>();
			Vector3 right = Vector3.right;
			Vector3 up = Vector3.up;
			Vector3 forward = Vector3.forward;
			Color color = new Color(0.65f, 0.9f, 1f);
			Color color2 = new Color(0.18f, 0.76f, 0.92f);
			Color color3 = new Color(1f, 0.53f, 0.16f);
			for (int i = -1; i <= 1; i += 2)
			{
				Strip(new Vector3(-35.20231f, 0.503f, i), right, forward, 1.16f, 0.056f, color);
				Vector3 center = new Vector3(-36.633457f, 1.854082f, 2.538867f * (float)i);
				Vector3 axis = new Vector3(0.619144f, 0.784512f, -0.034655f * (float)i);
				Vector3 normal = new Vector3(0.777446f, -0.618589f, -0.113687f * (float)i);
				Strip(center, normal, axis, 1.78f, 0.048f, 0.73f * color);
				Strip(new Vector3(-22.509f, -0.742f, 1.9f * (float)i), right, forward, 1.56f, 0.026f, 0.68f * color3);
			}
			float[] array = new float[4] { -23.6625f, -21.10669f, -17.69269f, -14.2937f };
			foreach (float x in array)
			{
				Vector3 vector = new Vector3(x, 1.6f, 6.24f);
				Vector3 normalized = new Vector3(0f, 1f, -0.43f).normalized;
				Strip(vector + normalized * 0.12f, right, normalized, 0.98f, 0.049f, new Color(0.87f, 0.62f, 0.36f));
				Strip(vector - normalized * 0.51f, right, normalized, 0.15f, 0.057f, 0.76f * color3);
			}
			for (int k = 0; k < 4; k++)
			{
				Strip(new Vector3(-13.64f + (float)k * 0.66f, -0.99179f, -2.22f), up, right, 0.48f, 0.032f, 0.84f * color3);
			}
			Strip(new Vector3(-11.58605f, -0.69f, 0f), right, forward, 0.8f, 0.018f, 0.88f * color2);
			Strip(new Vector3(-4.47075f, 1.239f, -1.03f), right, forward, 0.166f, 0.007f, 0.72f * color2, 0.002f);
			array = new float[2] { -3.9f, 3.25f };
			foreach (float z in array)
			{
				Vector3 vector2 = new Vector3(-33.6f, 2.08f, z);
				Quad(vector2, forward * 2.55f, up * 2.47f, new Color(0.078f, 0.138f, 0.172f), 0f, glass: true);
				Quad(vector2 - up * 0.088f, forward * 2.05f, up * 0.2f, new Color(0.046f, 0.078f, 0.08f), 0f, glass: true);
			}
			Quad(new Vector3(-14.31f, 1.02f, 5.3f), right * 2.65f, up * 1.58f, new Color(0.065f, 0.104f, 0.121f), 0f, glass: true);
			Mesh mesh = new Mesh
			{
				name = "Dock cabin luminaires"
			};
			mesh.SetVertices(pos);
			mesh.SetUVs(0, uv);
			mesh.SetUVs(1, flags);
			mesh.SetColors(colors);
			mesh.SetTriangles(indices, 0);
			mesh.RecalculateBounds();
			_meshes.Add(mesh);
			Material material = new Material(value)
			{
				name = "Dock cabin lighting",
				renderQueue = 3023
			};
			material.SetFloat(ConcealLerpId, 0f);
			_materials.Add(material);
			_dockFittings = new GameObject("Dock cabin fittings")
			{
				layer = 28
			};
			_dockFittings.transform.SetParent(StageRoot.transform, worldPositionStays: false);
			_dockFittings.AddComponent<MeshFilter>().sharedMesh = mesh;
			MeshRenderer meshRenderer = _dockFittings.AddComponent<MeshRenderer>();
			meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
			meshRenderer.receiveShadows = false;
			meshRenderer.sharedMaterial = material;
			_log?.LogInfo("[Bridge] Dock cabin radiance patches: " + pos.Count / 4);
		}
		void Quad(Vector3 origin, Vector3 along, Vector3 across, Color item, float aperture, bool glass)
		{
			int count = pos.Count;
			for (int l = 0; l < 4; l++)
			{
				float num = ((l % 2 != 0) ? 1 : (-1));
				float num2 = ((l >= 2) ? 1 : (-1));
				pos.Add(origin + num * along + num2 * across);
				uv.Add(new Vector2(num, num2));
				flags.Add(new Vector2(aperture, glass ? 1 : 0));
				colors.Add(item);
			}
			indices.AddRange(new int[6]
			{
				count,
				count + 2,
				count + 1,
				count + 2,
				count + 3,
				count + 1
			});
		}
		void Strip(Vector3 vector5, Vector3 vector4, Vector3 vector3, float length, float width, Color color4, float offset = 0.007f)
		{
			Vector3 normalized2 = vector3.normalized;
			Vector3 normalized3 = Vector3.Cross(vector4, normalized2).normalized;
			Quad(vector5 + vector4 * offset, normalized2 * (length / 0.71f * 0.5f), normalized3 * (width * 4.6f), color4, 0.108695656f, glass: false);
		}
	}

	private void ApplyDockLighting()
	{
		if (!_dockVistaActive)
		{
			RestoreDockLighting();
		}
		else
		{
			if (_dockLights != null || StageRoot == null || StageCamera == null)
			{
				return;
			}
			DockLightState dockLightState = (_dockLights = new DockLightState
			{
				Key = MainLightColorVec,
				Clear = StageCamera.backgroundColor
			});
			try
			{
				MainLightColorVec = new Vector4(0.105f, 0.135f, 0.165f, 1f);
				StageCamera.backgroundColor = new Color(0.022f, 0.031f, 0.047f, 1f);
				if (_dockFittings == null)
				{
					BuildDockFittings();
				}
				if (_dockFittings != null)
				{
					_dockFittings.SetActive(value: true);
				}
				if (_tableLinear != null)
				{
					_tableLinear.SetVector(BumpMapStId, new Vector4(1f, 0f, 0f, 0f));
				}
				dockLightState.Hide(_skyDomeRenderer);
				int num = 0;
				MeshRenderer[] componentsInChildren = StageRoot.GetComponentsInChildren<MeshRenderer>(includeInactive: true);
				foreach (MeshRenderer meshRenderer in componentsInChildren)
				{
					if (meshRenderer.name.StartsWith("VFXMesh_light_CM", StringComparison.Ordinal))
					{
						dockLightState.Hide(meshRenderer);
						num++;
					}
				}
				foreach (Material material in _materials)
				{
					if (material == null || material.shader == null)
					{
						continue;
					}
					if (material.shader.name == "ElmoLounge/RoomBakedGI_BridgeMeasured")
					{
						if (!dockLightState.Receivers.ContainsKey(material))
						{
							Vector4 vector = material.GetVector(FinalTintId);
							dockLightState.Receivers.Add(material, vector);
							vector.w = -1f;
							material.SetVector(FinalTintId, vector);
						}
					}
					else if (material.shader.name == "ElmoLounge/BridgeDust" && !dockLightState.Dust.ContainsKey(material))
					{
						Vector4 vector2 = material.GetVector(BaseColorId);
						dockLightState.Dust.Add(material, vector2);
						Vector4 b = ((material.GetVector(FinalTintId).x > 0.5f) ? new Vector4(0.87f, 1.1f, 1.28f, 1f) : new Vector4(1.38f, 1.84f, 2.16f, 1f));
						material.SetVector(BaseColorId, Vector4.Scale(vector2, b));
					}
				}
				_log?.LogInfo($"[Bridge] Dock lighting: {dockLightState.Receivers.Count} surfaces, {num} shafts off, {dockLightState.Dust.Count} cooled dust volumes.");
			}
			catch (Exception ex)
			{
				RestoreDockLighting();
				_log?.LogWarning("[Bridge] Restored cabin lighting after dock setup failed: " + ex.Message);
			}
		}
	}

	private void RestoreDockLighting()
	{
		DockLightState dockLights = _dockLights;
		if (dockLights == null)
		{
			return;
		}
		if (_dockFittings != null)
		{
			_dockFittings.SetActive(value: false);
		}
		if (_tableLinear != null)
		{
			_tableLinear.SetVector(BumpMapStId, Vector4.zero);
		}
		MainLightColorVec = dockLights.Key;
		if (StageCamera != null)
		{
			StageCamera.backgroundColor = dockLights.Clear;
		}
		foreach (Renderer item in dockLights.Hidden)
		{
			if (item != null)
			{
				item.enabled = true;
			}
		}
		foreach (KeyValuePair<Material, Vector4> receiver in dockLights.Receivers)
		{
			if (receiver.Key != null)
			{
				receiver.Key.SetVector(FinalTintId, receiver.Value);
			}
		}
		foreach (KeyValuePair<Material, Vector4> item2 in dockLights.Dust)
		{
			if (item2.Key != null)
			{
				item2.Key.SetVector(BaseColorId, item2.Value);
			}
		}
		_dockLights = null;
	}

	private void RestorePanelPose()
	{
		foreach (HangingPanel panel in _panels)
		{
			if (panel.Adjusted && panel.Anchor != null)
			{
				panel.Anchor.localRotation = panel.Unconstrained;
			}
			panel.Adjusted = false;
		}
	}

	private void GatherHangingPanels(GameObject owner)
	{
		_panelOwner = owner;
		_panels.Clear();
		if (owner == null)
		{
			return;
		}
		Dictionary<string, SortedDictionary<int, Transform>> dictionary = new Dictionary<string, SortedDictionary<int, Transform>>();
		SkinnedMeshRenderer[] componentsInChildren = owner.GetComponentsInChildren<SkinnedMeshRenderer>(includeInactive: true);
		for (int i = 0; i < componentsInChildren.Length; i++)
		{
			Transform[] bones = componentsInChildren[i].bones;
			foreach (Transform transform in bones)
			{
				if (transform == null)
				{
					continue;
				}
				string text = transform.name;
				if (text.IndexOf("PmxJacket_C", StringComparison.OrdinalIgnoreCase) < 0)
				{
					continue;
				}
				int num = text.LastIndexOf("_R", StringComparison.Ordinal);
				if (num > 0 && int.TryParse(text.Substring(num + 2), out var result))
				{
					text = text.Substring(0, num);
					if (!dictionary.TryGetValue(text, out var value))
					{
						dictionary.Add(text, value = new SortedDictionary<int, Transform>());
					}
					value[result] = transform;
				}
			}
		}
		foreach (SortedDictionary<int, Transform> value2 in dictionary.Values)
		{
			if (value2.Count < 4)
			{
				continue;
			}
			Transform transform2 = null;
			Transform transform3 = null;
			foreach (Transform value3 in value2.Values)
			{
				if (transform2 == null && owner.transform.InverseTransformPoint(value3.position).y <= 1.08f)
				{
					transform2 = value3;
				}
				transform3 = value3;
			}
			if (transform3 != null && transform2 != null && transform3 != transform2 && transform3.IsChildOf(transform2))
			{
				_panels.Add(new HangingPanel
				{
					Anchor = transform2,
					Hem = transform3
				});
			}
		}
		_log?.LogInfo("[Bridge] Standing outerwear panels: " + _panels.Count);
	}

	private void SettleHangingPanels()
	{
		GameObject gameObject = _adjutantActor?.Root;
		if ((object)_panelOwner != gameObject)
		{
			GatherHangingPanels(gameObject);
		}
		if (gameObject == null)
		{
			return;
		}
		Transform transform = gameObject.transform;
		foreach (HangingPanel panel in _panels)
		{
			if (panel.Anchor == null || panel.Hem == null)
			{
				continue;
			}
			Vector3 vector = transform.InverseTransformPoint(panel.Anchor.position);
			Vector3 vector2 = transform.InverseTransformPoint(panel.Hem.position);
			Vector3 direction = vector2 - vector;
			if (!(direction.y > -0.16f) && !(vector2.z > -0.14f))
			{
				float num = Mathf.Max(0f, new Vector2(vector2.x, vector2.z).magnitude - 0.215f);
				if (!(num < 0.003f))
				{
					float num2 = Mathf.Min(0.7f, 1.25f * num / Mathf.Max(0.2f, new Vector2(vector2.x, vector2.z).magnitude));
					Vector3 direction2 = new Vector3(vector2.x * (1f - num2 * 0.96f), vector2.y, vector2.z * (1f - num2)) - vector;
					Vector3 fromDirection = transform.TransformDirection(direction);
					Vector3 toDirection = transform.TransformDirection(direction2);
					Quaternion to = Quaternion.FromToRotation(fromDirection, toDirection);
					panel.Unconstrained = panel.Anchor.localRotation;
					panel.Anchor.rotation = Quaternion.RotateTowards(Quaternion.identity, to, 42f) * panel.Anchor.rotation;
					panel.Adjusted = true;
				}
			}
		}
	}

	private static Vector3 Eyes(AdjutantGaze g)
	{
		if (g.Pair != null)
		{
			return g.Head.TransformPoint(g.Pair.Center);
		}
		if ((bool)g.LeftIris && (bool)g.RightIris)
		{
			return (g.LeftIris.position + g.RightIris.position) * 0.5f;
		}
		if (!g.Left || !g.Right)
		{
			return g.Head.position;
		}
		return (g.Left.position + g.Right.position) * 0.5f;
	}

	private static float PupilSpacing(AdjutantGaze g)
	{
		return Mathf.Clamp((g.Pair != null) ? g.Head.TransformVector(g.Pair.Left.Center - g.Pair.Right.Center).magnitude : (((bool)g.Left && (bool)g.Right) ? Vector3.Distance(g.Left.position, g.Right.position) : 0f), 0.054f, 0.097f);
	}

	private static void BlendLens(Camera camera, Vector3 pivot, Vector3 source, Quaternion before, float home, Vector3 destination, Quaternion to, float fov, float t)
	{
		if (!(t <= 0f))
		{
			if (t >= 1f)
			{
				camera.transform.SetPositionAndRotation(destination, to);
				camera.fieldOfView = fov;
				return;
			}
			Vector3 vector = Quaternion.Inverse(before) * (pivot - source);
			Vector3 vector2 = Quaternion.Inverse(to) * (pivot - destination);
			float num = Mathf.Tan(home * (MathF.PI / 180f) * 0.5f);
			float num2 = Mathf.Tan(fov * (MathF.PI / 180f) * 0.5f);
			float num3 = Mathf.Lerp(num, num2, t);
			Quaternion quaternion = Quaternion.Slerp(before, to, t);
			float num4 = Mathf.Exp(Mathf.Lerp(Mathf.Log(Mathf.Max(0.05f, vector.z)), Mathf.Log(Mathf.Max(0.05f, vector2.z)), t));
			Vector2 vector3 = Vector2.Lerp(new Vector2(vector.x, vector.y) / (num * Mathf.Max(0.05f, vector.z)), new Vector2(vector2.x, vector2.y) / (num2 * Mathf.Max(0.05f, vector2.z)), t);
			Vector3 vector4 = new Vector3(vector3.x * num3, vector3.y * num3, 1f) * num4;
			camera.transform.SetPositionAndRotation(pivot - quaternion * vector4, quaternion);
			camera.fieldOfView = 2f * Mathf.Atan(num3) * 57.29578f;
		}
	}

	internal void RequestFaceExit()
	{
		if (!Performing)
		{
			_zoomTarget = 0f;
		}
	}

	private void FrameFace(float zoom, AdjutantGaze g)
	{
		Camera stageCamera = StageCamera;
		Vector3 vector = Eyes(g);
		Vector3 normalized = (vector - stageCamera.transform.position).normalized;
		Vector3 up = StageRoot.transform.up;
		Quaternion quaternion = Quaternion.LookRotation(normalized, up);
		float num = Mathf.Clamp(PupilSpacing(g) * 5.6f, 0.34f, 0.49f);
		Vector3 destination = vector - quaternion * (Vector3.forward * (num * 65f / 24f) + Vector3.up * (num * 0.045f));
		BlendLens(stageCamera, vector, stageCamera.transform.position, stageCamera.transform.rotation, stageCamera.fieldOfView, destination, quaternion, 2f * Mathf.Atan(12f / 65f) * 57.29578f, EaseSelection(zoom));
	}

	private bool CanContact()
	{
		if ((bool)_adjutantActor?.Sight?.Head && (bool)_adjutantActor.Root && (bool)_adjutantActor.HeadRenderer && _adjutantActor.Resident != null && (bool)StageCamera && (bool)StageRoot && StageRoot.activeInHierarchy && !IsHoloModeTarget)
		{
			return HoloFlightProgress < 0.005f;
		}
		return false;
	}

	internal bool PortraitHit(Vector2 vp, bool headOnly)
	{
		if (!CanContact() || Performing)
		{
			return false;
		}
		AdjutantGaze sight = _adjutantActor.Sight;
		Vector3 vector = Eyes(sight);
		Camera stageCamera = StageCamera;
		Vector3 vector2 = stageCamera.WorldToViewportPoint(vector);
		if (vector2.z <= 0f)
		{
			return false;
		}
		float num = (stageCamera.WorldToViewportPoint(vector + stageCamera.transform.right * PupilSpacing(sight)).x - vector2.x) * stageCamera.aspect;
		if (!(num > 0f))
		{
			return false;
		}
		float num2 = (vp.x - vector2.x) * stageCamera.aspect / num;
		float num3 = (vp.y - vector2.y) / num;
		if (headOnly)
		{
			if ((bool)sight.LeftIris && (bool)sight.RightIris)
			{
				Vector3 vector3 = stageCamera.WorldToViewportPoint(sight.LeftIris.position) - stageCamera.WorldToViewportPoint(sight.RightIris.position);
				float num4 = Mathf.Atan2(vector3.y, vector3.x * stageCamera.aspect);
				if (Mathf.Abs(num4) > MathF.PI / 2f)
				{
					num4 -= Mathf.Sign(num4) * MathF.PI;
				}
				float num5 = num2 * Mathf.Cos(num4) + num3 * Mathf.Sin(num4);
				num3 = num3 * Mathf.Cos(num4) - num2 * Mathf.Sin(num4);
				num2 = num5;
			}
			return num2 * num2 / 1.8769f + (num3 - 0.12f) * (num3 - 0.12f) / 2.9584f <= 1f;
		}
		if (Mathf.Abs(num2) < ((num3 < -1.5f) ? 3f : 1.56f) && num3 < 2f)
		{
			return num3 > -9f;
		}
		return false;
	}

	internal bool ZoomFace(Vector2 vp, float scroll)
	{
		if (Performing || !CanContact() || Mathf.Abs(scroll) < 0.01f)
		{
			return false;
		}
		if (_zoomTarget <= 0f && !PortraitHit(vp, headOnly: false))
		{
			return false;
		}
		_zoomTarget = ((scroll > 0f) ? 1f : 0f);
		return true;
	}

	internal bool StartFace(Vector2 vp)
	{
		if (!PortraitHit(vp, headOnly: true) || _lastTouchFrame == Time.frameCount)
		{
			return false;
		}
		_lastTouchFrame = Time.frameCount;
		SpawnedDollActor adjutantActor = _adjutantActor;
		string model = adjutantActor.Resident.Model;
		string text = Path.Combine(_assetsDir, "Interaction");
		try
		{
			if (string.IsNullOrEmpty(model) || Path.GetFileName(model) != model)
			{
				return false;
			}
			string path = Path.Combine(text, "Motions", model + ".bin");
			string text2 = Path.Combine(text, "Motions", model + ".around.bin");
			if (File.Exists(text2) && UnityEngine.Random.value < 0.5f)
			{
				path = text2;
			}
			string choiceId = adjutantActor.ChoiceId;
			string text3 = Path.ChangeExtension(path, ".passage");
			if (!string.IsNullOrEmpty(choiceId))
			{
				string[] array = choiceId.Split('.');
				if (array.Length > 1 && array[1].Length > 0 && array[1].Length <= 60 && Array.TrueForAll(array[1].ToCharArray(), (char c) => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_'))
				{
					string text4 = Path.ChangeExtension(path, array[1] + ".passage");
					if (File.Exists(text4))
					{
						text3 = text4;
					}
				}
			}
			if (_recentTake == null || _lastTake != text3)
			{
				_recentTake = new FaceTrack(path, model, text3);
				_lastTake = text3;
			}
			if (_take != null)
			{
				return false;
			}
			_take = new FaceTake(this, adjutantActor, _recentTake, text, _faceZoom);
			_zoomTarget = (_faceZoom = 0f);
			_log.LogInfo("[Contact] Begin " + adjutantActor.ChoiceId + " " + _recentTake.Info.clip + " " + _take.Duration.ToString("F3") + " outfit=resident junction=" + (_recentTake.PassageData?.Binding ?? "default") + " sounds=" + _take.Media.Expected + " effects=" + _take.Effects.Gates + " layered=" + _take.Layered + " particles=" + _take.Effects.Emitters + " draws=" + _take.Effects.SurfaceCount);
			return true;
		}
		catch (Exception ex)
		{
			_log.LogError("[Contact] Preparation failed " + model + " " + ex);
			EndFace(complete: false);
			return false;
		}
	}

	private void UpdateFace(float dt)
	{
		try
		{
			if (!CanContact() || (_take != null && _take.Actor != _adjutantActor))
			{
				EndFace(complete: false);
			}
			else if (_take != null)
			{
				if (!_take.Tick(dt))
				{
					EndFace(complete: true);
				}
			}
			else if (_zoomTarget > 0f || _faceZoom > 0f)
			{
				_faceZoom = Mathf.MoveTowards(_faceZoom, _zoomTarget, dt * 1.85f);
				if (_faceZoom > 0f)
				{
					FrameFace(_faceZoom, _adjutantActor.Sight);
				}
			}
		}
		catch (Exception ex)
		{
			_log.LogError("[Contact] Playback stopped safely " + ex);
			EndFace(complete: false);
		}
	}

	private void EndFace(bool complete)
	{
		_faceZoom = (_zoomTarget = 0f);
		FaceTake take = _take;
		_take = null;
		if (take != null)
		{
			_log.LogInfo("[Contact] " + (complete ? "Finish " : "Release ") + take.Track.Info.clip + " events=" + take.Media.Triggered + " audible=" + take.Media.Audible + " gates=" + take.Effects.Shown + "/" + take.Effects.Gates);
			take.Dispose();
		}
	}

	private void DropFace()
	{
		EndFace(complete: false);
		_recentTake = null;
		_lastTake = null;
		_cinematicLens?.Dispose();
		_cinematicLens = null;
		_faceAssets?.Dispose();
		_faceAssets = null;
	}

	private static Vector3 Pos27(float[] v, int j = 0)
	{
		return new Vector3(v[j], v[j + 1], v[j + 2]);
	}

	private static Quaternion Rot27(float[] v, int j)
	{
		return new Quaternion(v[j], v[j + 1], v[j + 2], v[j + 3]).normalized;
	}

	private static void Place27(Transform t, float[] v, int i)
	{
		t.SetLocalPositionAndRotation(Pos27(v, i), Rot27(v, i + 3));
		t.localScale = Pos27(v, i + 7);
	}

	private static AdjutantGaze BindAdjutantGaze(Transform root, Transform[] proxy, Dictionary<string, int> ids)
	{
		if (proxy == null || ids == null)
		{
			return null;
		}
		AdjutantGaze adjutantGaze = new AdjutantGaze
		{
			Root = root,
			Head = Bone("Head_M"),
			Neck = Bone("Neck_M"),
			Left = Bone("Face_Base_Eye_L"),
			Right = Bone("Face_Base_Eye_R")
		};
		if (adjutantGaze.Head == null)
		{
			return null;
		}
		if (adjutantGaze.Neck != null && !adjutantGaze.Head.IsChildOf(adjutantGaze.Neck))
		{
			adjutantGaze.Neck = null;
		}
		if (adjutantGaze.Left == null || adjutantGaze.Right == null || !adjutantGaze.Left.IsChildOf(adjutantGaze.Head) || !adjutantGaze.Right.IsChildOf(adjutantGaze.Head))
		{
			adjutantGaze.Left = (adjutantGaze.Right = null);
		}
		if (adjutantGaze.Left != null)
		{
			Transform transform = Bone("Face_Eye_L");
			Transform transform2 = Bone("Face_Eye_R");
			if (transform != null && transform2 != null && transform.parent == adjutantGaze.Left && transform2.parent == adjutantGaze.Right)
			{
				adjutantGaze.LeftIris = transform;
				adjutantGaze.RightIris = transform2;
			}
		}
		return adjutantGaze;
		Transform Bone(string key)
		{
			if (!ids.TryGetValue(key, out var value) || (uint)value >= proxy.Length)
			{
				return null;
			}
			return proxy[value];
		}
	}

	private void BindIrisSurfaces(AdjutantGaze g, Mesh mesh, Transform[] bones, bool portrait)
	{
		if (g == null || !mesh || !mesh.isReadable)
		{
			return;
		}
		Matrix4x4[] bind = mesh.bindposes;
		g.HeadAxis = OpticalAxis(g.Head);
		g.NeckAxis = OpticalAxis(g.Neck);
		g.LeftAxis = OpticalAxis(g.Left);
		g.RightAxis = OpticalAxis(g.Right);
		if (g.LeftIris == null || g.RightIris == null)
		{
			return;
		}
		float spacing = Vector3.Distance(g.Left.position, g.Right.position);
		g.LeftRadius = (g.RightRadius = spacing * 0.2f);
		int num = Array.IndexOf(bones, g.LeftIris);
		int num2 = Array.IndexOf(bones, g.RightIris);
		Vector3[] vertices;
		BoneWeight[] weights;
		if (num >= 0 && num2 >= 0)
		{
			vertices = mesh.vertices;
			weights = mesh.boneWeights;
			if (weights.Length == vertices.Length && num < bind.Length && num2 < bind.Length && (!portrait || !BindLensPair(g, bones, bind, vertices, weights, num, num2)))
			{
				g.LeftRadius = Radius(num, g.LeftIris);
				g.RightRadius = Radius(num2, g.RightIris);
				_log?.LogInfo($"[Bridge] Iris extents (m) {g.LeftRadius:F5}/{g.RightRadius:F5}, socket spacing {spacing:F5}.");
			}
		}
		Vector3 OpticalAxis(Transform joint)
		{
			int num3 = (joint ? Array.IndexOf(bones, joint) : (-1));
			if (num3 < 0 || num3 >= bind.Length)
			{
				return Vector3.zero;
			}
			return bind[num3].MultiplyVector(Vector3.forward).normalized;
		}
		float Radius(int id, Transform iris)
		{
			int num3 = 0;
			Vector3 lhs = Vector3.positiveInfinity;
			Vector3 lhs2 = Vector3.negativeInfinity;
			for (int i = 0; i < weights.Length; i++)
			{
				if (weights[i].boneIndex0 == id && !(weights[i].weight0 < 0.95f))
				{
					Vector3 rhs = bind[id].MultiplyPoint3x4(vertices[i]);
					lhs = Vector3.Min(lhs, rhs);
					lhs2 = Vector3.Max(lhs2, rhs);
					num3++;
				}
			}
			float num4 = 0.5f * Mathf.Min(iris.TransformVector((lhs2.x - lhs.x) * Vector3.right).magnitude, iris.TransformVector((lhs2.y - lhs.y) * Vector3.up).magnitude);
			if (num3 < 4 || !(num4 > 0.001f) || !(num4 < spacing * 0.46f))
			{
				return spacing * 0.2f;
			}
			return num4;
		}
	}

	private static void ProjectIris(Transform eye, Transform iris, Quaternion rest, float radius)
	{
		Vector3 vector = iris.position - eye.position;
		float magnitude = vector.magnitude;
		if (!(magnitude <= radius) && !(radius <= 0f))
		{
			Vector3 a = eye.parent.rotation * rest * Quaternion.Inverse(eye.rotation) * vector;
			iris.position = eye.position + Vector3.Lerp(a, vector, radius / magnitude);
		}
	}

	private void RestoreAdjutantGaze()
	{
		RestoreGaze(_adjutantActor?.Sight);
	}

	private static void RestoreGaze(AdjutantGaze g)
	{
		if (g?.Guides != null)
		{
			foreach (var guide in g.Guides) guide.Restore();
		}
		if (g != null && g.Applied)
		{
			if (g.Neck != null)
			{
				g.Neck.localRotation = g.NeckPose;
			}
			if (g.Head != null)
			{
				g.Head.localRotation = g.HeadPose;
			}
			if (g.Left != null)
			{
				g.Left.localRotation = g.LeftPose;
			}
			if (g.Right != null)
			{
				g.Right.localRotation = g.RightPose;
			}
			if (g.LeftIris != null)
			{
				g.LeftIris.localPosition = g.LeftPosition;
			}
			if (g.RightIris != null)
			{
				g.RightIris.localPosition = g.RightPosition;
			}
			if (g.Pair != null)
			{
				g.LeftIris.localRotation = g.LeftTipPose;
				g.RightIris.localRotation = g.RightTipPose;
			}
			g.Applied = false;
		}
	}

	private void ApplyAdjutantGaze()
	{
		AdjutantGaze adjutantGaze = _adjutantActor?.Sight;
		if (!_gazeEnabled || adjutantGaze == null || adjutantGaze.Failed || adjutantGaze.Head == null || adjutantGaze.Root == null || !adjutantGaze.Root.gameObject.activeInHierarchy || StageCamera == null || adjutantGaze.Applied)
		{
			return;
		}
		float holoFlightProgress = HoloFlightProgress;
		float num = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.015f, 0.285f, holoFlightProgress));
		if (num <= 0.0001f)
		{
			return;
		}
		Vector3 target = StageCamera.transform.position;
		Vector3 vector = target - adjutantGaze.Head.position;
		if (vector.sqrMagnitude < 0.04f)
		{
			return;
		}
		float value = Vector3.Dot(vector.normalized, adjutantGaze.Root.forward);
		num *= Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.19f, 0.6f, value));
		if (num <= 0.0001f)
		{
			return;
		}
		try
		{
			if (adjutantGaze.Solver == null)
			{
				Transform[] array = ((!(adjutantGaze.Neck != null)) ? Array.Empty<Transform>() : new Transform[1] { adjutantGaze.Neck });
				Transform[] array2 = ((!(adjutantGaze.Left != null) || !(adjutantGaze.Right != null)) ? Array.Empty<Transform>() : new Transform[2] { adjutantGaze.Left, adjutantGaze.Right });
				IKSolverLookAt iKSolverLookAt = new IKSolverLookAt
				{
					clampSmoothing = 2
				};
				if (!iKSolverLookAt.SetChain(array, adjutantGaze.Head, array2, adjutantGaze.Root))
				{
					throw new InvalidOperationException("Look-at chain did not initialise.");
				}
				if (adjutantGaze.HeadAxis.sqrMagnitude > 0.9f)
				{
					iKSolverLookAt.head.axis = adjutantGaze.HeadAxis;
				}
				if ((bool)adjutantGaze.Neck && adjutantGaze.NeckAxis.sqrMagnitude > 0.9f)
				{
					iKSolverLookAt.spine[0].axis = adjutantGaze.NeckAxis;
				}
				if (array2.Length == 2)
				{
					if (adjutantGaze.LeftAxis.sqrMagnitude > 0.9f)
					{
						iKSolverLookAt.eyes[0].axis = adjutantGaze.LeftAxis;
					}
					if (adjutantGaze.RightAxis.sqrMagnitude > 0.9f)
					{
						iKSolverLookAt.eyes[1].axis = adjutantGaze.RightAxis;
					}
				}
				adjutantGaze.Solver = iKSolverLookAt;
				_log?.LogInfo($"[Bridge] FinalIK look-at ready: {_adjutantActor.ChoiceId}, neck={array.Length}, eyes={array2.Length}");
			}
			adjutantGaze.HeadPose = adjutantGaze.Head.localRotation;
			if (adjutantGaze.Neck != null)
			{
				adjutantGaze.NeckPose = adjutantGaze.Neck.localRotation;
			}
			if (adjutantGaze.Left != null)
			{
				adjutantGaze.LeftPose = adjutantGaze.Left.localRotation;
			}
			if (adjutantGaze.Right != null)
			{
				adjutantGaze.RightPose = adjutantGaze.Right.localRotation;
			}
			if (adjutantGaze.LeftIris != null)
			{
				adjutantGaze.LeftPosition = adjutantGaze.LeftIris.localPosition;
			}
			if (adjutantGaze.RightIris != null)
			{
				adjutantGaze.RightPosition = adjutantGaze.RightIris.localPosition;
			}
			adjutantGaze.Applied = true;
			adjutantGaze.Solver.SetLookAtWeight(num, adjutantGaze.Weights.x, adjutantGaze.Weights.y, adjutantGaze.Weights.z, 0.5f, 0.5f, 0.5f);
			if (adjutantGaze.Pair != null)
			{
				adjutantGaze.LeftTipPose = adjutantGaze.LeftIris.localRotation;
				adjutantGaze.RightTipPose = adjutantGaze.RightIris.localRotation;
				TrackLens(adjutantGaze, target, num);
				return;
			}
			Vector3 vector2 = ((adjutantGaze.Left != null && adjutantGaze.Right != null) ? ((adjutantGaze.Left.position + adjutantGaze.Right.position) * 0.5f) : adjutantGaze.Head.position);
			Vector3 vector3 = target - vector2;
			float num2 = Mathf.Atan2(vector3.y, new Vector2(vector3.x, vector3.z).magnitude) * 57.29578f;
			float rise = Mathf.Tan(Mathf.Clamp((num2 - 4.5f) * 0.58f, -2f, 7f) * (MathF.PI / 180f));
			if (adjutantGaze.Neck != null)
			{
				adjutantGaze.Solver.SetIKPosition(LevelAt(adjutantGaze.Neck.position));
				adjutantGaze.Solver.SolveSpine();
			}
			adjutantGaze.Solver.SetIKPosition(LevelAt(adjutantGaze.Head.position));
			adjutantGaze.Solver.SolveHead();
			if (adjutantGaze.Left != null && adjutantGaze.Right != null)
			{
				adjutantGaze.Solver.SetIKPosition(target);
				adjutantGaze.Solver.SolveEyes();
				IKSolverLookAt.LookAtBone[] eyes = adjutantGaze.Solver.eyes;
				foreach (IKSolverLookAt.LookAtBone obj in eyes)
				{
					Transform transform = obj.transform;
					Quaternion b = Quaternion.FromToRotation(obj.forward, target - transform.position);
					transform.rotation = Quaternion.Slerp(Quaternion.identity, b, num) * transform.rotation;
				}
			}
			if (adjutantGaze.LeftIris != null && adjutantGaze.RightIris != null)
			{
				ProjectIris(adjutantGaze.Left, adjutantGaze.LeftIris, adjutantGaze.LeftPose, adjutantGaze.LeftRadius);
				ProjectIris(adjutantGaze.Right, adjutantGaze.RightIris, adjutantGaze.RightPose, adjutantGaze.RightRadius);
			}
			Vector3 LevelAt(Vector3 joint)
			{
				Vector3 result = target;
				result.y = joint.y + new Vector2(target.x - joint.x, target.z - joint.z).magnitude * rise;
				return result;
			}
		}
		catch (Exception ex)
		{
			RestoreAdjutantGaze();
			adjutantGaze.Failed = true;
			_log?.LogWarning("[Bridge] Keeping the wardrobe pose for this rig. " + ex.Message);
		}
	}

	private bool BindLensPair(AdjutantGaze g, Transform[] bones, Matrix4x4[] bind, Vector3[] vertices, BoneWeight[] weights, int li, int ri)
	{
		int num = Array.IndexOf(bones, g.Head);
		if (num < 0 || num >= bind.Length || li < 0 || ri < 0 || g.HeadAxis.sqrMagnitude < 0.95f)
		{
			return false;
		}
		Matrix4x4 home = bind[num];
		Vector3 normalized = home.MultiplyVector(Vector3.up).normalized;
		if (Vector3.Cross(normalized, g.HeadAxis).sqrMagnitude < 0.8f)
		{
			return false;
		}
		Quaternion quaternion = Quaternion.LookRotation(g.HeadAxis, normalized);
		if (!Fit(li, g.Left, out var result) || !Fit(ri, g.Right, out var result2))
		{
			return false;
		}
		if (!(Vector3.Distance(result.Center, result2.Center) > 2f * Mathf.Max(result.Size, result2.Size)))
		{
			return false;
		}
		g.Pair = new LensPair
		{
			Left = result,
			Right = result2,
			Basis = quaternion,
			Center = (result.Center + result2.Center) * 0.5f
		};
		g.LeftAxis = result.Axis;
		g.RightAxis = result2.Axis;
		if ((bool)g.Neck && g.NeckAxis.sqrMagnitude < 0.9f)
		{
			g.NeckAxis = g.Neck.InverseTransformDirection(g.Head.TransformDirection(g.HeadAxis));
		}
		g.LeftRadius = g.Head.TransformVector(quaternion * Vector3.right * result.Size).magnitude;
		g.RightRadius = g.Head.TransformVector(quaternion * Vector3.right * result2.Size).magnitude;
		return true;
		bool Fit(int n, Transform eye, out IrisRest reference)
		{
			reference = default(IrisRest);
			int num2 = 0;
			Vector3 vector = Vector3.positiveInfinity;
			Vector3 vector2 = Vector3.negativeInfinity;
			Vector3 lhs = Vector3.positiveInfinity;
			Vector3 lhs2 = Vector3.negativeInfinity;
			for (int i = 0; i < weights.Length; i++)
			{
				if (weights[i].boneIndex0 == n && !(weights[i].weight0 < 0.95f))
				{
					Vector3 vector3 = vertices[i];
					Vector3 rhs = bind[n].MultiplyPoint3x4(vector3);
					vector = Vector3.Min(vector, rhs);
					vector2 = Vector3.Max(vector2, rhs);
					lhs = Vector3.Min(lhs, vector3);
					lhs2 = Vector3.Max(lhs2, vector3);
					num2++;
				}
			}
			if (num2 < 4)
			{
				return false;
			}
			Matrix4x4 matrix4x = home * bind[n].inverse;
			reference.Origin = matrix4x.MultiplyPoint3x4(Vector3.zero);
			reference.Center = matrix4x.MultiplyPoint3x4((vector + vector2) * 0.5f);
			reference.Orientation = matrix4x.rotation;
			reference.Socket = Quaternion.Inverse(g.Head.rotation) * eye.rotation;
			reference.Axis = Quaternion.Inverse(reference.Socket) * g.HeadAxis;
			float magnitude = home.MultiplyVector((lhs2.x - lhs.x) * Vector3.right).magnitude;
			float magnitude2 = home.MultiplyVector((lhs2.y - lhs.y) * Vector3.up).magnitude;
			reference.Size = 0.5f * Mathf.Min(magnitude, magnitude2);
			if (reference.Size > 0.0001f)
			{
				return reference.Size < 0.06f;
			}
			return false;
		}
	}

	private static void TrackLens(AdjutantGaze g,Vector3 lens,float weight)
	{
		var pair=g.Pair;
		var head=g.Head;
		var solver=g.Solver;
		solver.SetIKPosition(lens);
		if(g.Neck)solver.SolveSpine();
		solver.SolveHead();
		// Preserve the model's solver weights. A second head turn here
		// rotates the entire hair hierarchy through the posed shoulders.
		var center = head.TransformPoint(pair.Center);
		if (Vector3.Dot(head.TransformDirection(g.HeadAxis), (lens - center).normalized) < .1f) return;

		// Normalize both controls before solving. Each iris has a much
		// shorter effective radius than its skeletal animation lever.
		g.Left.rotation=head.rotation*pair.Left.Socket;
		g.Right.rotation=head.rotation*pair.Right.Socket;
		solver.SetIKPosition(lens);
		solver.SolveEyes();
		var forward=head.TransformDirection(g.HeadAxis);
		void Aim(Transform eye,Transform tip,IrisRest rest,Quaternion animated,Vector3 tipPos,Quaternion tipRot){
			Vector3 neutral=head.TransformPoint(rest.Center);
			Vector3 arm=head.TransformVector(g.HeadAxis*rest.Size);
			var pivot=neutral-arm;
			Vector3 ray=lens-pivot;
			var delta=Quaternion.FromToRotation(forward,ray);
			var destination=pivot+delta*arm;
			// Refine the base control to converge on the lens, not the
			// marker at the centre of the screen or the rig root.
			eye.rotation=Quaternion.FromToRotation(eye.TransformDirection(rest.Axis),lens-eye.position)*eye.rotation;
			if(weight<1f)eye.localRotation=Quaternion.Slerp(animated,eye.localRotation,weight);
			tip.SetPositionAndRotation(destination+delta*head.TransformVector(rest.Origin-rest.Center),
				delta*head.rotation*rest.Orientation);
			if(weight<1f){
				tip.localRotation=Quaternion.Slerp(tipRot,tip.localRotation,weight);
				tip.localPosition=Vector3.Lerp(tipPos,tip.localPosition,weight);
			}
		}
		Aim(g.Left,g.LeftIris,pair.Left,g.LeftPose,g.LeftPosition,g.LeftTipPose);
		Aim(g.Right,g.RightIris,pair.Right,g.RightPose,g.RightPosition,g.RightTipPose);
	}

	private static void LightSheet(ProjectionMesh light, Vector3 source, Vector3[] rim, float t)
	{
		for (int i = 0; i < 4; i++)
		{
			Vector3 vector = rim[i];
			Vector3 b = rim[(i + 1) & 3];
			float num = i switch
			{
				3 => 0.082f,
				1 => 0.052f,
				_ => 0.126f,
			};
			float num2 = 0.5f + 0.47f * Mathf.Sin(t * 0.96f + (float)i * 2.75f);
			Vector3 a = source;
			Vector3 vector2 = Vector3.Lerp(source, vector, 0.64f);
			Vector3 c = vector;
			float f = 0f;
			for (int j = 1; j <= 22; j++)
			{
				float num3 = (float)j / 22f;
				Vector3 vector3 = Vector3.Lerp(vector, b, num3);
				float num4 = Mathf.SmoothStep(0f, 1f, Mathf.Min(num3, 1f - num3) * 5.8f);
				float num5 = Mathf.Clamp01(1f - Mathf.Abs(num2 - num3) * 6f);
				float num6 = num4 * num * (0.71f + 0.54f * num5 + 0.19f * Mathf.Cos(num3 * 47f + t * 1.63f));
				Vector3 vector4 = Vector3.Lerp(source, vector3, 0.025f);
				Vector3 vector5 = Vector3.Lerp(source, vector3, 0.64f);
				light.Face(a, vector4, vector2, vector5, 0.65f, 0.54f, f, num6, 0.84f, 0.83f);
				light.Face(vector2, vector5, c, vector3, 0.54f, 0.48f, f, num6, 0.83f, 0f);
				a = vector4;
				vector2 = vector5;
				c = vector3;
				f = num6;
			}
		}
	}

	private static void DrawFlutes(ProjectionMesh light, Vector3 source, Vector3[] rim, float clock)
	{
		for (int i = 0; i < 7; i++)
		{
			float num = 0.5f + 0.5f * Mathf.Cos(clock * 1.47f + 2.37f * (float)i);
			float f = clock * 0.54f + (float)i * 1.91f;
			int num2 = ((i >= 4) ? ((i >= 6) ? 1 : 2) : 0);
			float num3 = ((i < 4) ? (0.13f + 0.232f * (float)i) : ((i < 6) ? (0.29f + 0.4f * (float)(i - 4)) : 0.46f));
			num3 += 0.045f * Mathf.Sin(f);
			Vector3 vector = Vector3.Lerp(rim[num2], rim[(num2 + 1) & 3], num3);
			Vector3 a = Vector3.Lerp(source, vector, 0.064f);
			Vector3 vector2 = Vector3.Lerp(source, vector, 0.28f + 0.19f * num);
			Vector3 b = Vector3.Lerp(source, vector, 0.98f);
			float num4 = Mathf.Clamp(Vector2.Distance(light.Project(source), light.Project(vector)) * 0.063f, 16f, 39f);
			float num5 = (0.049f + 0.09f * num) * ((num2 == 2) ? 0.8f : 1f);
			light.Stroke(a, vector2, 2.3f, num4 * 0.56f, 0.73f, 0.65f, 0f, num5);
			light.Stroke(vector2, b, num4 * 0.56f, num4, 0.65f, 0.55f, num5, 0f);
		}
	}

	private static void DrawAperture(ProjectionMesh light, Vector3 source, Vector3 centre, Vector3[] corners, float clock, float focus)
	{
		Vector3 normalized = (centre - source).normalized;
		if (normalized.sqrMagnitude < 0.5f)
		{
			return;
		}
		Vector3 right = Vector3.Cross(Vector3.up, normalized).normalized;
		Vector3 up = Vector3.Cross(normalized, right);
		Vector3 vector = source + normalized * 0.012f;
		for (int i = 0; i < 2; i++)
		{
			float num = clock * 1.57f + (float)i * MathF.PI;
			float num2 = ((i == 0) ? 1.38f : 0.7f) + 0.18f * Mathf.Sin(clock * 2.4f);
			float num3 = 0.0152f + 0.0012f * Mathf.Sin(clock * 2.1f + (float)i);
			Vector3 a = vector + Radial(num) * num3;
			for (int j = 1; j <= 13; j++)
			{
				float num4 = (float)j / 13f;
				Vector3 vector2 = vector + Radial(num + num2 * num4) * num3;
				float num5 = Mathf.Sin(MathF.PI * num4);
				light.Stroke(a, vector2, 0.98f, 1.16f, 0.78f, 0.97f, 0.34f + 0.27f * num5, 0.31f + 0.29f * num5);
				a = vector2;
			}
		}
		for (int k = 0; k < 2; k++)
		{
			float num6 = clock * 1.72f + MathF.PI * (float)k;
			Vector3 vector3 = vector + Radial(num6) * 0.0124f;
			float num7 = 0.5f + 0.5f * Mathf.Cos(num6 * 1.26f + (float)k * 0.69f);
			float num8 = 0.42f + 0.42f * num7;
			float t = 0.18f + 0.12f * Mathf.Sin(num6);
			float t2 = 0.54f + 0.24f * Mathf.Cos(num6);
			Vector3 vector4 = Vector3.Lerp(Vector3.Lerp(corners[0], corners[1], t), Vector3.Lerp(corners[3], corners[2], t), t2);
			float num9 = Vector2.Distance(light.Project(vector3), light.Project(vector4));
			if (!(num9 < 22f))
			{
				Vector3 b = Vector3.Lerp(vector3, vector4, Mathf.Min(0.81f, (47f + 38f * num7) / num9));
				light.Stroke(vector3, b, 2.6f, 0.7f, 0.98f, 0.78f, 0.32f * num8, 0f);
				light.Stroke(vector3, b, 1.34f, 0.72f, 1f, 0.97f, num8, 0.06f * num8);
			}
		}
		for (int l = 0; l < 7; l++)
		{
			float num10 = Mathf.Repeat(clock * (0.675f + 0.042f * (float)l) + (float)l * 0.372f, 1f);
			float num11 = clock * 1.09f + 2.39996f * (float)l;
			int num12 = l & 3;
			float t3 = 0.5f + 0.482f * Mathf.Cos(num11);
			Vector3 cross = Vector3.Lerp(corners[num12], corners[(num12 + 1) & 3], t3);
			Vector3 port = vector + 0.0095f * Radial(num11);
			Vector2 start = light.Project(port);
			Vector2 vector5 = light.Project(cross);
			Vector2 step = vector5 - start;
			float extent = step.magnitude;
			if (!(extent < 18f))
			{
				float b2 = extent;
				float num13 = Mathf.Sin(MathF.PI * num10) * 0.85f;
				float num14 = Mathf.Lerp(5f, b2, num10);
				float offset = Mathf.Max(1f, num14 - (24f + num13 * (49f + (float)l * 8f + 18f * focus)));
				float num15 = num13 * (0.92f + 0.08f * focus);
				if (l % 2 == 0)
				{
					num15 *= 0.78f;
				}
				Vector3 a2 = Along(offset);
				Vector3 vector6 = Along(num14 - 2f);
				Vector3 b3 = Along(num14);
				light.Stroke(a2, vector6, 1.8f, 4.2f, 0.46f, 0.86f, 0f, 0.226f * num15);
				light.Stroke(a2, vector6, 0.78f, 1.64f, 0.86f, 0.999f, 0.15f * num15, num15);
				light.Stroke(vector6, b3, 1.64f, 0.87f, 0.999f, 0.98f, num15, 0.04f);
				light.Glow(light.Project(vector6), vector6.z, 4.3f, 0.89f, 0.26f * num15);
			}
			Vector3 Along(float num17)
			{
				float num16 = num17 / extent;
				return light.Lift(start + step * num16, 1f / Mathf.Lerp(1f / port.z, 1f / cross.z, num16));
			}
		}
		Vector3 Radial(float angle)
		{
			return right * Mathf.Cos(angle) + up * Mathf.Sin(angle);
		}
	}

	private bool CreateMenuBeam()
	{
		if (_lightUnavailable)
		{
			return false;
		}
		if (_projectionRays != null)
		{
			return true;
		}
		if (!_shaders.ContainsKey("ElmoLounge/BridgeAntLight") || !_shaders.ContainsKey("ElmoLounge/BridgeAntLens"))
		{
			return false;
		}
		try
		{
			Texture2D texture2D = new Texture2D(64, 64, TextureFormat.RGBA32, mipChain: false, linear: true)
			{
				name = "Bridge.EmitterSpectrum",
				wrapMode = TextureWrapMode.Clamp,
				filterMode = FilterMode.Bilinear
			};
			Color32[] array = new Color32[4096];
			for (int i = 0; i < 64; i++)
			{
				float num = (float)i / 63f;
				Color color = ((num < 0.55f) ? Color.Lerp(new Color(0.032f, 0.32f, 0.86f), new Color(0.025f, 0.89f, 1f), num / 0.55f) : Color.Lerp(new Color(0.025f, 0.89f, 1f), new Color(0.82f, 1f, 1f), (num - 0.55f) / 0.45f));
				for (int j = 0; j < 64; j++)
				{
					color.a = (float)j / 63f;
					array[j * 64 + i] = color;
				}
			}
			texture2D.SetPixels32(array);
			texture2D.Apply(updateMipmaps: false, makeNoLongerReadable: true);
			_textures[texture2D.name] = texture2D;
			_projectionFilm = new ProjectionMesh(this, "Projector.Film", texture2D, additive: false);
			_projectionRays = new ProjectionMesh(this, "Projector.Light", texture2D, additive: true);
			_log?.LogInfo("[Bridge] Dinergate light connected to four menu receivers.");
			return true;
		}
		catch (Exception ex)
		{
			_lightUnavailable = true;
			_log?.LogWarning("[Bridge] Projector unavailable. Keeping menu input active. " + ex.Message);
			return false;
		}
	}

	internal void StopMenuBeam()
	{
		_projectionFilm?.Hide();
		_projectionRays?.Hide();
		_projectionPower = 0f;
	}

	internal bool DrawMenuBeam(BridgeReceiver[] plates, float power, float clock)
	{
		if (StageCamera == null || _antEye == null || !_antEye.gameObject.activeInHierarchy || !StageCamera.isActiveAndEnabled || power <= 0.001f || HoloFlightProgress >= 0.22f || !CreateMenuBeam())
		{
			StopMenuBeam();
			return false;
		}
		float num = Mathf.Tan(StageCamera.fieldOfView * (MathF.PI / 180f) * 0.5f);
		Vector2 vector = new Vector2(1080f * StageCamera.aspect, 1080f);
		ProjectionMesh projectionFilm = _projectionFilm;
		ProjectionMesh projectionRays = _projectionRays;
		projectionFilm.Begin(vector, num, power);
		projectionRays.Begin(vector, num, power);
		Vector3 vector2 = (_beamFocus = Vector3.Lerp(plates[1].Spot, plates[2].Spot, 0.758f));
		_restReceiver = Vector2.Scale(projectionRays.Project(vector2), new Vector2(1f / vector.x, 1f / vector.y));
		if (_optic != null)
		{
			AimCompanion(StageCamera.transform.TransformPoint(vector2));
		}
		Vector3[] beamCorners = _beamCorners;
		beamCorners[0] = plates[0].Corners[0];
		beamCorners[1] = plates[0].Corners[1];
		beamCorners[2] = plates[6].Corners[2];
		beamCorners[3] = plates[4].Corners[3];
		Vector3 vector3 = StageCamera.WorldToViewportPoint(_antEye.position);
		if (vector3.z <= StageCamera.nearClipPlane + 0.08f || vector3.x <= 0f || vector3.x >= 1f || vector3.y <= 0f || vector3.y >= 1f)
		{
			StopMenuBeam();
			return false;
		}
		Vector2 vector4 = Vector2.Scale(vector3, vector);
		float num2 = vector3.z - 0.004f;
		Vector3 vector5 = ((_optic == null) ? projectionRays.Lift(vector4, num2) : StageCamera.transform.InverseTransformPoint(_antEye.position + 0.004f * _antEye.forward));
		float num3 = Mathf.Clamp(11.9988f / (vector3.z * num), 9f, 66f);
		_projectionAxis = (projectionRays.Project(vector2) - vector4).normalized;
		_projectionPower = power;
		if (_optic != null)
		{
			UpdateOpticScatter();
		}
		float num4 = 0f;
		for (int i = 0; i < plates.Length; i++)
		{
			num4 = Mathf.Max(num4, plates[i].Focus);
		}
		LightSheet(projectionRays, vector5, beamCorners, clock);
		DrawFlutes(projectionRays, vector5, beamCorners, clock);
		for (int j = 1; j <= 11; j++)
		{
			float num5 = (float)j / 11f;
			float num6 = 1f + 0.085f * Mathf.Sin(3.4f * clock - 6.2f * num5);
			float num7 = Mathf.Lerp(0.008f, 0.017f, num5) * num6;
			projectionRays.Slice(vector5, beamCorners, num5, Mathf.Lerp(0.69f, 0.36f, num5), num7);
			if (j % 3 == 0)
			{
				projectionFilm.Slice(vector5, beamCorners, num5, 0.32f, num7 * 0.81f);
			}
		}
		foreach (BridgeReceiver bridgeReceiver in plates)
		{
			for (int l = 1; l <= 5; l++)
			{
				float num8 = 0.5f + 0.1f * (float)l;
				projectionRays.Slice(vector5, bridgeReceiver.Corners, num8, 0.51f, 0.023f * (0.6f + num8 + 0.68f * bridgeReceiver.Focus), 6);
			}
			Vector3 spot = bridgeReceiver.Spot;
			if (bridgeReceiver.Focus > 0.01f)
			{
				projectionRays.Glow(projectionRays.Project(spot), spot.z, 28f + 58f * bridgeReceiver.Focus, 0.46f, 0.24f * bridgeReceiver.Focus);
			}
			if (bridgeReceiver.Focus > 0.01f || bridgeReceiver.Touch > 0.01f)
			{
				for (int m = 1; m <= 11; m++)
				{
					float num9 = (float)m / 11f;
					Vector3 p = Vector3.Lerp(vector5, spot, num9);
					float energy = (0.038f * bridgeReceiver.Focus + 0.052f * bridgeReceiver.Touch) * Mathf.Sin(num9 * 2.2f);
					projectionRays.Glow(projectionRays.Project(p), p.z, 14f + 62f * num9, 0.58f, energy);
				}
			}
		}
		for (int n = 0; n < 35; n++)
		{
			float t = Mathf.Repeat((float)n * 0.381966f, 1f);
			float t2 = Mathf.Repeat((float)n * 0.75488f, 1f);
			float num10 = Mathf.Repeat(clock * (0.18f + 0.073f * (float)(n % 4)) + (float)n * 0.7082039f, 1f);
			Vector3 b = Vector3.Lerp(Vector3.Lerp(beamCorners[0], beamCorners[1], t), Vector3.Lerp(beamCorners[3], beamCorners[2], t), t2);
			float num11 = Mathf.Sin(num10 * MathF.PI);
			projectionRays.Stroke(Vector3.Lerp(vector5, b, num10 - 0.004f - 0.003f * (float)(n % 5)), Vector3.Lerp(vector5, b, num10), 0.86f, 1.16f, 0.26f, 0.74f, 0f, 0.47f * num11);
		}
		DrawAperture(projectionRays, vector5, vector2, beamCorners, clock, num4);
		projectionRays.Glow(vector4, num2, 2.6f * num3, 0.46f, 0.12f);
		projectionRays.Glow(vector4, num2, 0.56f * num3, 0.86f, 0.36f);
		projectionRays.Glow(vector4 + _projectionAxis * num3 * 0.57f, num2 - 0.02f, 1.68f * num3, 0.55f, 0.17f);
		projectionFilm.End();
		projectionRays.End();
		return true;
	}

	private void RecordOpticScatter()
	{
		if (_shaders.TryGetValue("ElmoLounge/BridgeOpticalScatter", out var value) && !(value == null) && value.isSupported)
		{
			if (_opticScatter == null)
			{
				_opticScatter = new Material(value)
				{
					name = "Bridge.OpticalScatter"
				};
				_materials.Add(_opticScatter);
				_opticScatter.SetFloat(ConcealLerpId, 0f);
				_opticScatter.SetVector(BaseColorId, Vector4.zero);
			}
			_afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, _opticScatter, 0, 0);
		}
	}

	private void UpdateOpticScatter()
	{
		if (_opticScatter == null)
		{
			return;
		}
		_opticScatter.SetVector(BaseColorId, Vector4.zero);
		if (_antEye == null || _antBody == null || StageCamera == null || StageDisplayTexture == null || !_antEye.gameObject.activeInHierarchy || HoloFlightProgress > 0.23f)
		{
			return;
		}
		Vector3 position = _antEye.position;
		Vector3 vector = StageCamera.transform.position - position;
		Vector3 forward = _antEye.forward;
		float num = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.24f, 0.92f, Vector3.Dot(forward, vector.normalized)));
		float num2 = (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.07f, 0.22f, HoloFlightProgress))) * num;
		Vector3 vector2 = StageCamera.WorldToViewportPoint(position);
		if (!(vector2.z < StageCamera.nearClipPlane) && !(num2 <= 0f))
		{
			int width = StageDisplayTexture.width;
			int height = StageDisplayTexture.height;
			Vector3 vector3 = StageCamera.WorldToViewportPoint(position + 0.08f * forward);
			Vector2 a = new Vector2((vector3.x - vector2.x) * (float)width, (vector3.y - vector2.y) * (float)height).normalized;
			if (a.sqrMagnitude < 0.5f)
			{
				a = Vector2.right;
			}
			if (_projectionPower > 0f)
			{
				a = Vector2.Lerp(a, _projectionAxis, _projectionPower).normalized;
			}
			float z = 0.036f * (float)height / (2f * vector2.z * Mathf.Tan(StageCamera.fieldOfView * (MathF.PI / 180f) * 0.5f));
			_opticScatter.SetVector(FinalTintId, new Vector4(1f / (float)width, 1f / (float)height, width, height));
			_opticScatter.SetVector(AoeSelectColorId, new Vector4(a.x, a.y, 0f, 0f));
			_opticScatter.SetVector(BaseColorId, new Vector4(vector2.x, vector2.y, z, num2));
		}
	}

	private string ResolveRole(object catalog, string raw)
	{
		if (raw == "$follow_pmc" || string.IsNullOrEmpty(raw))
		{
			object obj = _daType?.GetField("Instance", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
			string raw2 = ((obj == null) ? null : (obj.GetType().GetProperty("ChoiceId", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj) as string));
			object character;
			string text = DollChoice(catalog, raw2, out character);
			if (text != null)
			{
				return text;
			}
			raw = "gfl2.groza.cn29186.base.default";
		}
		string text2 = DollId(catalog, raw) ?? raw;
		string text3 = RememberedLook(catalog, text2);
		if (text3 != null)
		{
			return text3;
		}
		if (catalog.GetType().GetProperty("PlayableCharacters", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(catalog) is IEnumerable enumerable)
		{
			foreach (object item in enumerable)
			{
				if (!IsBridgeDoll(item))
				{
					continue;
				}
				string text4 = item.GetType().GetField("id", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(item) as string;
				if (!(text4 != text2) || text2.StartsWith(text4 + ".", StringComparison.Ordinal))
				{
					string text5 = ((text4 == text2) ? null : RememberedLook(catalog, text4)) ?? FirstLook(item, text4);
					if (text5 != null)
					{
						return text5;
					}
				}
			}
		}
		string text6 = ResolveAdjutant(catalog, "gfl2.groza.cn29186.base.default");
		return RememberedLook(catalog, DollId(catalog, text6)) ?? text6;
	}

	private static string RememberedLook(object catalog, string key)
	{
		object obj = BridgeOutfits.Saved(catalog, key);
		return obj?.GetType().GetProperty("Id", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj) as string;
	}

	private static string FirstLook(object ch, string key)
	{
		if (!(ch.GetType().GetField("skins", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(ch) is Array array))
		{
			return null;
		}
		foreach (object item in array)
		{
			if (item != null)
			{
				string text = item.GetType().GetField("id", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(item) as string;
				if (item.GetType().GetField("variants", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(item) is Array { Length: >=1 } array2 && !string.IsNullOrEmpty(text))
				{
					object value = array2.GetValue(0);
					return key + "." + text + "." + ((value?.GetType().GetField("id", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(value) as string) ?? "default");
				}
			}
		}
		return null;
	}

	internal void PreviewRole(string role)
	{
		_previewRole = role;
		if (IsLoaded && (bool)StageRoot && StageRoot.activeInHierarchy)
		{
			ForceRefreshDolls();
		}
	}

	internal static void InstallPortrait(Harmony harmony)
	{
		Assembly assembly;
		if (Chainloader.PluginInfos.TryGetValue("local.gfl2.destroyerappearance", out var value) && (bool)value.Instance)
		{
			assembly = value.Instance.GetType().Assembly;
			Type type = Env("SubjectEnvironment");
			Type type2 = Env("NativeLayer");
			_subjectAnchor = Member(type, "Anchor");
			_sunDir = Member(type, "Direction");
			_shadowDir = Member(type, "CastVector");
			_sunColor = Member(type, "MainColor");
			_keyColor = Member(type, "PaintedSun");
			_coefficients = Member(type, "SH");
			_decode = Member(type, "ReflectionDecode");
			_lampPos = Member(type2, "lightsPos");
			_lampColor = Member(type2, "lightsCol");
			_lampCone = Member(type2, "lightsAtt");
			_lampAxis = Member(type2, "lightsDir");
			_chosen = Member(type2, "chosen");
			MethodInfo method = Env("RaidLightMemory").GetMethod("Rotate", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[2]
			{
				typeof(SphericalHarmonicsL2),
				typeof(Quaternion)
			}, null);
			_rotateLight = (Func<SphericalHarmonicsL2, Quaternion, SphericalHarmonicsL2>)Delegate.CreateDelegate(typeof(Func<SphericalHarmonicsL2, Quaternion, SphericalHarmonicsL2>), method);
			MethodInfo method2 = type.GetMethod("UpdateStudio", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[2]
			{
				typeof(Camera),
				typeof(double)
			}, null);
			MethodInfo method3 = type2.GetMethod("Nearby", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			MethodInfo method4 = type2.GetMethod("Before", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[1] { typeof(Camera) }, null);
			if (method2 == null || method4 == null || method3 == null || method3.ReturnType != typeof(int) || method3.GetParameters().Length != 5)
			{
				throw new MissingMethodException("Wardrobe portrait hooks unavailable");
			}
			HarmonyMethod harmonyMethod = new HarmonyMethod(typeof(BridgeSceneStage), "ClearPortraitSubject");
			harmony.Patch(method4, harmonyMethod, harmonyMethod);
			harmony.Patch(method2, null, new HarmonyMethod(typeof(BridgeSceneStage), "ApplyPortraitKey"));
			harmony.Patch(method3, null, new HarmonyMethod(typeof(BridgeSceneStage), "ApplyPortraitLamp"));
		}
		Type Env(string n)
		{
			return assembly.GetType("Gfl2.Destroyer.Rendering." + n, throwOnError: true);
		}
		static FieldInfo Member(Type type3, string name)
		{
			return type3.GetField(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) ?? throw new MissingFieldException(type3.Name, name);
		}
	}

	private static SphericalHarmonicsL2 ReadSH()
	{
		SphericalHarmonicsL2 result = default(SphericalHarmonicsL2);
		for (int i = 0; i < 3; i++)
		{
			result[i, 3] = FrontSH[0][i];
			result[i, 1] = FrontSH[1][i];
			result[i, 2] = FrontSH[2][i];
			result[i, 4] = FrontSH[4][i];
			result[i, 5] = FrontSH[5][i];
			result[i, 6] = FrontSH[6][i] / 3f;
			result[i, 7] = FrontSH[7][i];
			result[i, 8] = FrontSH[8][i];
			result[i, 0] = FrontSH[3][i] + result[i, 6];
		}
		return result;
	}

	private static void ClearPortraitSubject()
	{
		_litSubject = null;
		if (!_portraitOwner)
		{
			return;
		}
		SpawnedDollActor[] escortActors = _portraitOwner._escortActors;
		foreach (SpawnedDollActor spawnedDollActor in escortActors)
		{
			if (spawnedDollActor?.Post != null)
			{
				spawnedDollActor.Post.LightSubject = null;
			}
		}
	}

	private static void ApplyPortraitKey(object __instance, Camera __0)
	{
		BridgeSceneStage portraitOwner = _portraitOwner;
		if (_studioFailed || !portraitOwner || !portraitOwner.PortraitLightEnabled || portraitOwner.StageCamera != __0)
		{
			return;
		}
		SpawnedDollActor adjutantActor = portraitOwner._adjutantActor;
		try
		{
			if (adjutantActor == null || !adjutantActor.Root || !adjutantActor.Root.activeInHierarchy || _subjectAnchor.GetValue(__instance) != adjutantActor.RigInstance)
			{
				portraitOwner.FitMapKey(__instance);
				return;
			}
			Vector3 forward = Vector3.ProjectOnPlane((adjutantActor.Sight?.Head ?? adjutantActor.Root.transform).position - __0.transform.position, Vector3.up);
			if (!(forward.sqrMagnitude < 0.04f))
			{
				Quaternion quaternion = Quaternion.LookRotation(forward, Vector3.up);
				Vector3 vector = quaternion * new Vector3(0.5449f, 0.3746066f, -0.75014f).normalized;
				_sunDir.SetValue(__instance, vector);
				_shadowDir.SetValue(__instance, vector);
				Color color = new Color(0.9f, 0.9f, 0.9f, 0.9f);
				_sunColor.SetValue(__instance, color);
				_keyColor.SetValue(__instance, color);
				_coefficients.SetValue(__instance, _rotateLight(SoftRoom, quaternion));
				_decode.SetValue(__instance, new Vector4(0.6038274f, 1f, 0f, 0f));
				_litSubject = __instance;
				if (++portraitOwner._portraitFrames == 1)
				{
					Plugin.Log?.LogInfo("[Bridge] Refit portrait key and SH on active adjutant.");
				}
			}
		}
		catch (Exception e)
		{
			StopPortrait(e);
		}
	}

	private static void ApplyPortraitLamp(object __instance, object __1, bool __3, bool __4, ref int __result)
	{
		BridgeSceneStage portraitOwner = _portraitOwner;
		if (_studioFailed || !portraitOwner || !__3 || __4 || __result != 0 || !portraitOwner.PortraitLightEnabled || __1 == null || !portraitOwner.StageCamera)
		{
			return;
		}
		try
		{
			if (__1 != _litSubject)
			{
				if (portraitOwner.FitMapLamp(__instance, __1))
				{
					__result = 1;
				}
				return;
			}
			SpawnedDollActor adjutantActor = portraitOwner._adjutantActor;
			if (adjutantActor != null && (bool)adjutantActor.Root && adjutantActor.Root.activeInHierarchy && _subjectAnchor.GetValue(__1) == adjutantActor.RigInstance)
			{
				Transform transform = adjutantActor.Root.transform;
				Vector3 vector = transform.position + Vector3.up * 5.37024f + transform.right * 0.0199f - transform.forward * 0.01469f;
				((Vector4[])_lampPos.GetValue(__instance))[0] = new Vector4(vector.x, vector.y, vector.z, 1f);
				((Vector4[])_lampColor.GetValue(__instance))[0] = new Vector4(5.83478f, 8f, 7.88508f, 8f);
				((Vector4[])_lampCone.GetValue(__instance))[0] = new Vector4(0.01f, 2.77778f, 19.77245f, -18.58002f);
				Vector4[] array = (Vector4[])_lampAxis.GetValue(__instance);
				array[0] = new Vector4(0f, 1f, 0f, 0f);
				array[4] = (array[8] = Vector4.zero);
				((Light[])_chosen.GetValue(__instance))[0] = null;
				if (++portraitOwner._lampFrames == 1)
				{
					Plugin.Log?.LogInfo("[Bridge] Refit upper lamp on active adjutant.");
				}
				__result = 1;
			}
		}
		catch (Exception e)
		{
			StopPortrait(e);
		}
	}

	private static void StopPortrait(Exception e)
	{
		_litSubject = null;
		_studioFailed = true;
		Plugin.Log?.LogWarning("[Bridge] Restoring standard studio: " + e.Message);
	}

	internal float TableAimX()
	{
		if (!StageCamera || !StageRoot || _bridgeCamFov < 1f)
		{
			return 0.395f;
		}
		Vector3 vector = Quaternion.Inverse(_bridgeCamLocalRot) * (RegionPoint(Vector2.one * 0.5f) - _bridgeCamLocalPos);
		float num = vector.z * 2f * StageCamera.aspect * Mathf.Tan(0.5f * _bridgeCamFov * (MathF.PI / 180f));
		if (!(num > 0.01f))
		{
			return 0.395f;
		}
		return Mathf.Clamp(0.5f + vector.x / num, 0.2f, 0.8f);
	}

	private void EnsureProjectionShadow()
	{
		Shader shader;
		if (_projectionCommand == null && !(StageCamera == null))
		{
			if (!_shaders.TryGetValue("ElmoLounge/BridgeGarmentShadow", out shader) || shader == null || !shader.isSupported || shader.passCount < 4)
			{
				_log?.LogWarning("[Bridge] No garment projection shader. Deck shadow remains available.");
				return;
			}
			_projectionCast = Pass("Cast");
			_projectionReceive = Pass("Receive");
			_projectionMultiply = Pass("Attenuate");
			_projectionMultiply.SetTexture(BaseMapId, Texture2D.blackTexture);
			_projectionCommand = new CommandBuffer
			{
				name = "ElmoBridge.DinergateGarmentShadow"
			};
			StageCamera.AddCommandBuffer(CameraEvent.AfterEverything, _projectionCommand);
		}
		Material Pass(string label)
		{
			Material material = new Material(shader);
			material.name = "ElmoBridge." + label;
			material.hideFlags = HideFlags.HideAndDontSave;
			material.SetFloat(ConcealLerpId, 0f);
			material.SetVector(BumpMapStId, Vector4.zero);
			return material;
		}
	}

	private static RenderTexture ProjectionTarget(string label, int w, int h)
	{
		RenderTextureFormat format = (SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.R8) ? RenderTextureFormat.R8 : RenderTextureFormat.ARGB32);
		RenderTexture renderTexture = new RenderTexture(w, h, (label == "GarmentCoverage") ? 24 : 0, format, RenderTextureReadWrite.Linear);
		renderTexture.name = "ElmoBridge." + label;
		renderTexture.antiAliasing = 1;
		renderTexture.useMipMap = false;
		renderTexture.autoGenerateMips = false;
		renderTexture.wrapMode = TextureWrapMode.Clamp;
		renderTexture.filterMode = FilterMode.Bilinear;
		renderTexture.hideFlags = HideFlags.HideAndDontSave;
		renderTexture.Create();
		return renderTexture;
	}

	private static void DropProjectionTexture(ref RenderTexture target)
	{
		if (!(target == null))
		{
			target.Release();
			UnityEngine.Object.Destroy(target);
			target = null;
		}
	}

	private void GatherProjectionSurfaces(GameObject actor)
	{
		_projectionActor = actor;
		_projectionSurfaces.Clear();
		if (actor == null)
		{
			return;
		}
		SkinnedMeshRenderer[] componentsInChildren = actor.GetComponentsInChildren<SkinnedMeshRenderer>(includeInactive: true);
		foreach (SkinnedMeshRenderer skinnedMeshRenderer in componentsInChildren)
		{
			Mesh sharedMesh = skinnedMeshRenderer.sharedMesh;
			if (sharedMesh == null || skinnedMeshRenderer.name == "DollSlot_2")
			{
				continue;
			}
			Material[] sharedMaterials = skinnedMeshRenderer.sharedMaterials;
			for (int j = 0; j < sharedMesh.subMeshCount && j < sharedMaterials.Length; j++)
			{
				Material material = sharedMaterials[j];
				if (!(material == null) && material.renderQueue < 3000 && material.name.IndexOf("ShadowProxy", StringComparison.OrdinalIgnoreCase) < 0)
				{
					_projectionSurfaces.Add(new ProjectionSurface
					{
						Renderer = skinnedMeshRenderer,
						Submesh = j
					});
				}
			}
		}
		_log?.LogInfo("[Bridge] Dinergate garment projection: " + _projectionSurfaces.Count + " receiver submeshes, " + 256 + "px local caster.");
	}

	private void TickProjectionShadow()
	{
		CommandBuffer projectionCommand = _projectionCommand;
		if (projectionCommand == null)
		{
			return;
		}
		projectionCommand.Clear();
		_projectionMultiply.SetTexture(BaseMapId, Texture2D.blackTexture);
		if (!_projectionEnabled || ProjectionShadowStrength <= 0f || _antPose == null || _antBody == null || !_antBody.gameObject.activeInHierarchy || StageCamera == null || StageRenderTexture == null || _alphaSealQuadMesh == null || !StageCamera.enabled || HoloFlightProgress > 0.27f)
		{
			return;
		}
		GameObject gameObject = _adjutantActor?.Root;
		if ((object)gameObject != _projectionActor)
		{
			GatherProjectionSurfaces(gameObject);
		}
		if (gameObject == null || !gameObject.activeInHierarchy || _projectionSurfaces.Count == 0)
		{
			return;
		}
		int width = StageDisplayTexture.width;
		int height = StageDisplayTexture.height;
		if (_casterMask == null)
		{
			_casterMask = ProjectionTarget("DinergateCaster", 256, 256);
		}
		if (_receiverMask == null || _receiverMask.width != width || _receiverMask.height != height)
		{
			DropProjectionTexture(ref _receiverMask);
			_receiverMask = ProjectionTarget("GarmentCoverage", width, height);
			_projectionReceive.SetTexture(BaseMapId, _casterMask);
		}
		if ((!_casterMask.IsCreated() && !_casterMask.Create()) || (!_receiverMask.IsCreated() && !_receiverMask.Create()))
		{
			return;
		}
		_projectionMultiply.SetTexture(BaseMapId, _receiverMask);
		Vector3 normalized = new Vector3(MainLightDirVec.x, MainLightDirVec.y, MainLightDirVec.z).normalized;
		if (normalized.sqrMagnitude < 0.9f)
		{
			return;
		}
		Vector3 vector = Vector3.Cross((Mathf.Abs(normalized.y) > 0.99f) ? Vector3.right : Vector3.up, normalized).normalized / 0.336f;
		Vector3 lhs = Vector3.Cross(normalized, vector);
		Vector3 rhs = _antBody.TransformPoint(new Vector3(0f, 0.314f, -0.027f));
		_projectionReceive.SetVector(BaseColorId, new Vector4(rhs.x, rhs.y, rhs.z, Mathf.Clamp01(ProjectionShadowStrength)));
		_projectionReceive.SetVector(FinalTintId, new Vector4(vector.x, vector.y, vector.z, 0f));
		_projectionReceive.SetVector(AoeSelectColorId, new Vector4(lhs.x, lhs.y, lhs.z, 0f));
		Matrix4x4 identity = Matrix4x4.identity;
		identity.SetRow(0, new Vector4(2f * vector.x, 2f * vector.y, 2f * vector.z, -2f * Vector3.Dot(vector, rhs)));
		identity.SetRow(1, new Vector4(2f * lhs.x, 2f * lhs.y, 2f * lhs.z, -2f * Vector3.Dot(lhs, rhs)));
		identity.SetRow(2, new Vector4(normalized.x, normalized.y, normalized.z, 0f - Vector3.Dot(normalized, rhs)));
		projectionCommand.SetRenderTarget(_casterMask);
		projectionCommand.SetViewport(new Rect(0f, 0f, 256f, 256f));
		projectionCommand.ClearRenderTarget(clearDepth: false, clearColor: true, Color.clear);
		projectionCommand.DrawMesh(_antPose, identity * _antBody.localToWorldMatrix, _projectionCast, 0, 0);
		projectionCommand.SetRenderTarget(_receiverMask);
		projectionCommand.SetViewport(new Rect(0f, 0f, width, height));
		projectionCommand.ClearRenderTarget(clearDepth: true, clearColor: true, Color.clear);
		projectionCommand.SetViewProjectionMatrices(StageCamera.worldToCameraMatrix, StageCamera.projectionMatrix);
		foreach (ProjectionSurface projectionSurface in _projectionSurfaces)
		{
			SkinnedMeshRenderer renderer = projectionSurface.Renderer;
			if (!(renderer == null) && renderer.enabled && !renderer.forceRenderingOff && renderer.gameObject.activeInHierarchy)
			{
				projectionCommand.DrawRenderer(renderer, _projectionReceive, projectionSurface.Submesh, 1);
			}
		}
		projectionCommand.SetRenderTarget(StageRenderTexture);
	}

	private void ReleaseProjectionShadow()
	{
		if (_projectionCommand != null)
		{
			if (StageCamera != null)
			{
				StageCamera.RemoveCommandBuffer(CameraEvent.AfterEverything, _projectionCommand);
			}
			_projectionCommand.Release();
			_projectionCommand = null;
		}
		DropProjectionTexture(ref _casterMask);
		DropProjectionTexture(ref _receiverMask);
		if (_projectionCast != null)
		{
			UnityEngine.Object.Destroy(_projectionCast);
		}
		if (_projectionReceive != null)
		{
			UnityEngine.Object.Destroy(_projectionReceive);
		}
		if (_projectionMultiply != null)
		{
			UnityEngine.Object.Destroy(_projectionMultiply);
		}
		_projectionCast = (_projectionReceive = (_projectionMultiply = null));
		_projectionActor = null;
		_projectionSurfaces.Clear();
	}

	private static bool DaisRail(SurfaceEntry item, int key)
	{
		if (item.name == "Batch_003_s_Aimo_machine_01")
		{
			if (key != 6)
			{
				return key == 40;
			}
			return true;
		}
		return false;
	}

	private void PrepareRoomVertices(SurfaceEntry item, Mesh mesh, Mesh part, Dictionary<int, List<int>> buckets)
	{
		List<Vector4> list = new List<Vector4>(mesh.vertexCount);
		bool flag = item.irradiance != null && item.irradiance.Length == mesh.vertexCount;
		bool flag2 = item.ambient != null && item.ambient.Length == mesh.vertexCount;
		for (int i = 0; i < mesh.vertexCount; i++)
		{
			list.Add(new Vector4(flag ? item.irradiance[i] : 0f, flag ? 1 : 0, 0f, flag2 ? (1f - (float)(int)item.ambient[i] / 255f) : 0f));
		}
		List<Vector3> pos;
		Dictionary<Vector3Int, int> weld;
		List<int> ids;
		if (item.name == "Batch_003_s_Aimo_machine_01" && !flag)
		{
			pos = new List<Vector3>(mesh.vertices);
			List<Vector3> list2 = new List<Vector3>(mesh.normals);
			List<Vector4> list3 = new List<Vector4>(mesh.tangents);
			List<Vector2> list4 = new List<Vector2>(mesh.uv);
			List<Vector2> list5 = new List<Vector2>(mesh.uv2);
			List<Color> list6 = new List<Color>(mesh.colors);
			bool flag3 = list6.Count == pos.Count;
			weld = new Dictionary<Vector3Int, int>();
			Dictionary<long, Vector3> dictionary = new Dictionary<long, Vector3>();
			ids = new List<int>();
			List<List<int>> list7 = new List<List<int>>();
			foreach (KeyValuePair<int, List<int>> bucket in buckets)
			{
				if (DaisRail(item, bucket.Key))
				{
					ids.AddRange(bucket.Value);
					list7.Add(bucket.Value);
				}
			}
			for (int j = 0; j < ids.Count; j += 3)
			{
				Vector3 vector = Face(j);
				for (int k = 0; k < 3; k++)
				{
					long key = Edge(ids[j + k], ids[j + (k + 1) % 3]);
					dictionary.TryGetValue(key, out var value);
					dictionary[key] = vector + value;
				}
			}
			int num = 0;
			foreach (List<int> item2 in list7)
			{
				for (int l = 0; l < item2.Count; l += 3)
				{
					int num2 = num + l;
					Vector3 vector2 = Face(num2);
					Vector3 zero = Vector3.zero;
					Vector3 zero2 = Vector3.zero;
					for (int m = 0; m < 3; m++)
					{
						int num3 = ids[num2 + (m + 1) % 3];
						int num4 = ids[num2 + (m + 2) % 3];
						Vector3 vector3 = dictionary[Edge(num3, num4)] - vector2;
						Vector3 normalized = (pos[num4] - pos[num3]).normalized;
						Vector3 vector4 = pos[ids[num2 + m]] - pos[num3];
						bool num5 = Vector3.Dot(vector2, vector3) < 0.91f && Vector3.Dot(vector3, vector4) < 5E-05f;
						zero2[m] = Vector3.Cross(vector4, normalized).magnitude;
						if (num5 && zero2[m] > 0.0001f)
						{
							zero[m] = 1f;
						}
					}
					for (int n = 0; n < 3; n++)
					{
						int index = ids[num2 + n];
						Vector3 vector5 = Vector3.one - zero;
						if (zero[n] > 0f)
						{
							vector5[n] = zero2[n];
						}
						item2[l + n] = pos.Count;
						pos.Add(pos[index]);
						list2.Add(list2[index]);
						list3.Add(list3[index]);
						list4.Add(list4[index]);
						list5.Add(list5[index]);
						if (flag3)
						{
							list6.Add(list6[index]);
						}
						list.Add(new Vector4(vector5.x, vector5.y, vector5.z, list[index].w));
					}
				}
				num += item2.Count;
			}
			if (pos.Count > 65535)
			{
				part.indexFormat = IndexFormat.UInt32;
			}
			part.subMeshCount = buckets.Count;
			part.SetVertices(pos);
			part.SetNormals(list2);
			part.SetTangents(list3);
			part.SetUVs(0, list4);
			part.SetUVs(1, list5);
			if (flag3)
			{
				part.SetColors(list6);
			}
			_log?.LogInfo("[Bridge] Dais rail triangles with physical edge attributes: " + ids.Count / 3);
		}
		part.SetUVs(2, list);
		long Edge(int a, int b)
		{
			int val = Vertex(a);
			int val2 = Vertex(b);
			return ((long)Math.Min(val, val2) << 32) | (uint)Math.Max(val, val2);
		}
		Vector3 Face(int num6)
		{
			Vector3 vector6 = pos[ids[num6]];
			return Vector3.Cross(pos[ids[num6 + 1]] - vector6, pos[ids[num6 + 2]] - vector6).normalized;
		}
		int Vertex(int index2)
		{
			Vector3Int key2 = Vector3Int.RoundToInt(pos[index2] * 100000f);
			if (!weld.TryGetValue(key2, out var value2))
			{
				value2 = (weld[key2] = weld.Count);
			}
			return value2;
		}
	}

	private bool FindRegion(out Image image)
	{
		image = null;
		EftScreenManager instance = EftScreenManager.Instance;
		if (instance == null || !instance.TryGetScreen(EEftScreenType.SelectLocation, out var screen) || !(screen is MatchMakerSelectionLocationScreen obj))
		{
			return false;
		}
		RectTransform rectTransform = NativeContainer?.GetValue(obj) as RectTransform;
		if (!rectTransform)
		{
			return false;
		}
		Transform parent = rectTransform.parent;
		while ((bool)parent && parent != ((Component)(object)screen).transform)
		{
			Image component = parent.GetComponent<Image>();
			if ((bool)component && (bool)component.sprite && !(component.sprite.rect.width < 256f))
			{
				image = component;
				break;
			}
			parent = parent.parent;
		}
		if (!image || !image.mainTexture)
		{
			return false;
		}
		RectTransform rectTransform2 = image.rectTransform;
		if (rectTransform2.rect.width <= 1f || rectTransform2.rect.height <= 1f || rectTransform.rect.width <= 1f || rectTransform.rect.height <= 1f)
		{
			return false;
		}
		Vector2 point = rectTransform2.InverseTransformPoint(rectTransform.TransformPoint(rectTransform.rect.min));
		Vector2 point2 = rectTransform2.InverseTransformPoint(rectTransform.TransformPoint(rectTransform.rect.max));
		point = Rect.PointToNormalized(rectTransform2.rect, point);
		point2 = Rect.PointToNormalized(rectTransform2.rect, point2);
		_mapInset = Rect.MinMaxRect(point.x, point.y, point2.x, point2.y);
		if (_mapInset.width > 0.5f)
		{
			return _mapInset.height > 0.5f;
		}
		return false;
	}

	private static Color32[] ReadField(Image image)
	{
		RenderTexture active = RenderTexture.active;
		RenderTexture temporary = RenderTexture.GetTemporary(640, 640, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
		Texture2D texture2D = null;
		try
		{
			Vector4 outerUV = DataUtility.GetOuterUV(image.overrideSprite ? image.overrideSprite : image.sprite);
			Graphics.Blit(image.mainTexture, temporary, new Vector2(outerUV.z - outerUV.x, outerUV.w - outerUV.y), new Vector2(outerUV.x, outerUV.y));
			RenderTexture.active = temporary;
			texture2D = new Texture2D(640, 640, TextureFormat.RGBA32, mipChain: false, linear: true);
			texture2D.ReadPixels(new Rect(0f, 0f, 640f, 640f), 0, 0, recalculateMipMaps: false);
			return texture2D.GetPixels32();
		}
		finally
		{
			RenderTexture.active = active;
			RenderTexture.ReleaseTemporary(temporary);
			if ((bool)texture2D)
			{
				UnityEngine.Object.Destroy(texture2D);
			}
		}
	}

	private static float Average(double[] sums, int x, int y, int radius)
	{
		int num = Math.Max(0, x - radius);
		int num2 = Math.Max(0, y - radius);
		int num3 = Math.Min(640, x + radius + 1);
		int num4 = Math.Min(640, y + radius + 1);
		return (float)((sums[num3 + num4 * 641] - sums[num + num4 * 641] - sums[num3 + num2 * 641] + sums[num + num2 * 641]) / (double)((num3 - num) * (num4 - num2)));
	}

	private static byte Unorm(float f)
	{
		return (byte)(Mathf.Clamp01(f) * 255f + 0.5f);
	}

	private Texture2D MakeField(Color32[] data)
	{
		double[] array = new double[410881];
		int[] array2 = new int[256];
		int num = 0;
		int num2 = 0;
		for (int i = 0; i < data.Length; i++)
		{
			Color32 color = data[i];
			int num3 = color.r * 54 + color.g * 183 + color.b * 19 >> 8;
			if (color.a < 18)
			{
				num2++;
			}
			if (num3 > 2 && color.a > 50)
			{
				array2[num3]++;
				num++;
			}
		}
		int num4 = 255;
		int num5 = 0;
		while (num4 > 5 && (float)num5 < (float)num * 0.035f)
		{
			num5 += array2[num4--];
		}
		if (num < 256)
		{
			throw new InvalidOperationException("No usable region image");
		}
		_log.LogInfo("[Bridge] Region field signal=" + num + " p96=" + num4 + " clear=" + num2);
		float num6 = 1f / (256f * (float)num4);
		float[] array3 = new float[409600];
		for (int j = 0; j < 640; j++)
		{
			double num7 = 0.0;
			for (int k = 0; k < 640; k++)
			{
				int num8 = k + j * 640;
				Color32 color2 = data[num8];
				float num9 = (float)(int)color2.a * 0.003921569f;
				num7 += (double)(array3[num8] = Mathf.Min(1.15f, (float)(54 * color2.r + 183 * color2.g + 19 * color2.b) * num6) * num9);
				array[(j + 1) * 641 + k + 1] = array[j * 641 + k + 1] + num7;
			}
		}
		for (int l = 0; l < 640; l++)
		{
			for (int m = 0; m < 640; m++)
			{
				int num10 = m + l * 640;
				float num11 = array3[num10];
				float num12 = Average(array, m, l, 2);
				float num13 = Average(array, m, l, 8);
				float num14 = Average(array, m, l, 21);
				float value = (float)Math.Min(Math.Min(m, 639 - m), Math.Min(l, 639 - l)) * (1f / 19f);
				float num15 = Mathf.Clamp01((num13 * 0.72f + num12 * 0.28f - 0.055f) * 4.5f) * Mathf.Clamp01(value);
				float f = Mathf.Clamp01((num14 * 0.54f + num13 * 0.34f + num12 * 0.12f) * 1.25f) * num15;
				float f2 = Mathf.Clamp01(num11 * 0.49f + Mathf.Max(0f, num11 - num12) * 1.9f + Mathf.Abs(num12 - num13) * 0.88f);
				float f3 = Mathf.Clamp01((0.19f - Mathf.Abs(num13 - 0.19f)) / 0.19f) * Mathf.Clamp01(6f * Mathf.Abs(num14 - num12));
				data[num10] = new Color32(Unorm(f), Unorm(f2), Unorm(num15), Unorm(f3));
			}
		}
		Texture2D texture2D = new Texture2D(640, 640, TextureFormat.RGBA32, mipChain: true, linear: true)
		{
			name = "Bridge.RegionSignal",
			anisoLevel = 6,
			filterMode = FilterMode.Trilinear,
			wrapMode = TextureWrapMode.Clamp
		};
		_textures.Add("@region", texture2D);
		texture2D.SetPixels32(data);
		texture2D.Apply(updateMipmaps: true, makeNoLongerReadable: false);
		return texture2D;
	}

	private static Vector3 Surface(Vector2 uv, float height)
	{
		return new Vector3(-14.375f + (0.5f - uv.y) * 3.1f, -0.172f + height * 0.205f, (uv.x - 0.5f) * 2.192f);
	}

	private Mesh Relief(Texture2D signal)
	{
		Vector3[] array = new Vector3[37249];
		Vector2[] array2 = new Vector2[37249];
		int[] array3 = new int[221184];
		_heights = new float[37249];
		int i = 0;
		int num = 0;
		for (; i < 193; i++)
		{
			for (int j = 0; j < 193; j++)
			{
				int num2 = i * 193 + j;
				Vector2 vector = new Vector2((float)j / 192f, (float)i / 192f);
				float r = signal.GetPixelBilinear(vector.x, vector.y).r;
				array2[num2] = vector;
				_heights[num2] = r;
				array[num2] = Surface(vector, r);
				if (j != 192 && i != 192)
				{
					array3[num++] = num2;
					array3[num++] = num2 + 193;
					array3[num++] = num2 + 1;
					array3[num++] = num2 + 1;
					array3[num++] = num2 + 193;
					array3[num++] = num2 + 193 + 1;
				}
			}
		}
		Mesh mesh = new Mesh
		{
			name = "Bridge.TarkovRelief"
		};
		_meshes.Add(mesh);
		mesh.vertices = array;
		mesh.uv = array2;
		mesh.triangles = array3;
		mesh.RecalculateNormals();
		mesh.RecalculateBounds();
		mesh.UploadMeshData(markNoLongerReadable: true);
		return mesh;
	}

	private Vector3 RegionPoint(Vector2 uv)
	{
		if (_heights == null)
		{
			return Surface(uv, 0.38f);
		}
		float num = Mathf.Clamp01(uv.x) * 192f;
		float num2 = Mathf.Clamp01(uv.y) * 192f;
		int num3 = Math.Min(191, (int)num);
		int num4 = Math.Min(191, (int)num2);
		num -= (float)num3;
		num2 -= (float)num4;
		int num5 = num4 * 193 + num3;
		float num6 = _heights[num5];
		float num7 = _heights[num5 + 1];
		float num8 = _heights[num5 + 192 + 1];
		float num9 = _heights[num5 + 192 + 2];
		float height = ((num + num2 < 1f) ? (num6 + (num7 - num6) * num + (num8 - num6) * num2) : (num9 + (num8 - num9) * (1f - num) + (num7 - num9) * (1f - num2)));
		return Surface(uv, height);
	}

	internal void TryBuildRegion()
	{
		if ((bool)_region || !_regionParent || _regionFailed || Time.unscaledTime < _nextRegionAttempt)
		{
			return;
		}
		_nextRegionAttempt = Time.unscaledTime + 1f;
		try
		{
			if (FindRegion(out var image))
			{
				if (!_shaders.TryGetValue("ElmoLounge/BridgeRegion", out var value) || !value || !value.isSupported)
				{
					throw new InvalidOperationException("Missing relief shader");
				}
				Stopwatch stopwatch = Stopwatch.StartNew();
				Texture2D texture2D = MakeField(ReadField(image));
				Mesh sharedMesh = Relief(texture2D);
				texture2D.Apply(updateMipmaps: false, makeNoLongerReadable: true);
				_markers = new Texture2D(512, 512, TextureFormat.RGBA32, mipChain: true, linear: true)
				{
					name = "Bridge.RegionMarks",
					filterMode = FilterMode.Trilinear,
					wrapMode = TextureWrapMode.Clamp,
					anisoLevel = 4
				};
				_textures.Add("@regionMarks", _markers);
				Material material = new Material(value)
				{
					name = "Tarkov.Topography",
					renderQueue = 3027
				};
				_materials.Add(material);
				material.SetTexture(BaseMapId, texture2D);
				material.SetTexture(BumpMapId, GetOrLoadTexture("BridgeTable_EffectLinear.rawtex"));
				material.SetTexture(RmoTexId, _markers);
				material.SetTexture(DissolveTexId, GetOrLoadTexture("BridgeTable_CutoffLinear.rawtex"));
				material.SetVector(BaseMapStId, new Vector4(1f, 1f, 0f, 0f));
				material.SetVector(AoeSelectColorId, new Vector4(-2f, -2f, 0f, 0f));
				material.SetFloat(ConcealLerpId, 0f);
				GameObject obj = new GameObject("Bridge.Region");
				obj.layer = 28;
				obj.transform.SetParent(_regionParent, worldPositionStays: false);
				obj.AddComponent<MeshFilter>().sharedMesh = sharedMesh;
				MeshRenderer meshRenderer = obj.AddComponent<MeshRenderer>();
				meshRenderer.sharedMaterial = material;
				meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
				meshRenderer.receiveShadows = false;
				meshRenderer.lightProbeUsage = LightProbeUsage.Off;
				meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
				_region = material;
				try
				{
					AttachChartLight();
				}
				catch (Exception ex)
				{
					_log?.LogWarning("[Bridge] Ceiling volume unavailable: " + ex.Message);
				}
				_log.LogInfo("[Bridge] Tarkov relief " + image.mainTexture.name + " inset=" + _mapInset.ToString("F5") + " cells=" + 36864 + " " + stopwatch.ElapsedMilliseconds + " ms");
			}
		}
		catch (Exception ex2)
		{
			_regionFailed = true;
			_log.LogWarning("[Bridge] Using the location list and glass only: " + ex2);
		}
	}

	private void TickRegion(float phase, float pan, float cut, float lines, float flow)
	{
		if ((bool)_region)
		{
			_region.SetVector(FinalTintId, new Vector4(Mathf.Repeat(phase, 120f), pan, cut, HoloFlightProgress));
			_region.SetVector(BaseColorId, new Vector4(lines, flow, 1f, 1f));
		}
	}

	public void SyncHoloBeacons(IReadOnlyList<HoloSectorNode> nodes, string selectedId)
	{
		_sectorTableLocalOffsets.Clear();
		if (nodes == null)
		{
			return;
		}
		int num = 19;
		Vector4 value = new Vector4(-2f, -2f, 0f, 0f);
		Rect rect = ((_mapInset.width > 0.5f) ? _mapInset : new Rect(0f, 0f, 1f, 1f));
		foreach (HoloSectorNode node in nodes)
		{
			Vector2 uv = rect.min + Vector2.Scale(rect.size, new Vector2(node.NormX, node.NormY));
			_sectorTableLocalOffsets[node.Id] = RegionPoint(uv);
			if (node.Id == selectedId)
			{
				value = new Vector4(uv.x, uv.y, 1f, node.Locked ? 1 : 0);
			}
			num = (num * 397) ^ uv.GetHashCode() ^ (node.Locked ? 1 : 0);
		}
		if (!_region || !_markers)
		{
			return;
		}
		_region.SetVector(AoeSelectColorId, value);
		if (_markerLayout == num)
		{
			return;
		}
		_markerLayout = num;
		Color32[] array = new Color32[262144];
		foreach (HoloSectorNode node2 in nodes)
		{
			Vector2 vector = (rect.min + Vector2.Scale(rect.size, new Vector2(node2.NormX, node2.NormY))) * 512f;
			for (int i = Math.Max(0, (int)vector.y - 14); i < Math.Min(512, (int)vector.y + 15); i++)
			{
				for (int j = Math.Max(0, (int)vector.x - 16); j < Math.Min(512, (int)vector.x + 17); j++)
				{
					float num2 = (float)j + 0.5f - vector.x;
					float num3 = ((float)i + 0.5f - vector.y) * 3.1f / 2.192f;
					float num4 = Mathf.Sqrt(num2 * num2 + num3 * num3);
					float f = Mathf.Exp((0f - num4) * num4 * 0.085f);
					float f2 = Mathf.Clamp01(1.5f - Mathf.Abs(num4 - 7f));
					float num5 = Mathf.Exp((0f - num4) * num4 * 0.014f);
					if (!(num4 > 16f))
					{
						array[512 * i + j] = new Color32(Unorm(f), Unorm(f2), Unorm(num5), Unorm(node2.Locked ? num5 : 0f));
					}
				}
			}
		}
		_markers.SetPixels32(array);
		_markers.Apply(updateMipmaps: true, makeNoLongerReadable: false);
	}

	internal float ScopeHeight(float x, float y)
	{
		if (_heights == null || x < 0f || x > 1f || y < 0f || y > 1f)
		{
			return 0f;
		}
		int num = Mathf.Min(191, (int)(x * 192f));
		int num2 = Mathf.Min(191, (int)(y * 192f));
		int num3 = num2 * 193 + num;
		float t = x * 192f - (float)num;
		float t2 = y * 192f - (float)num2;
		return Mathf.Lerp(Mathf.Lerp(_heights[num3], _heights[num3 + 1], t), Mathf.Lerp(_heights[num3 + 192 + 1], _heights[num3 + 192 + 2], t), t2);
	}

	internal Vector2 ScopePoint(HoloSectorNode site)
	{
		Vector2 vector = new Vector2(site.NormX, site.NormY);
		if (!(_mapInset.width > 0.5f))
		{
			return vector;
		}
		return _mapInset.min + Vector2.Scale(vector, _mapInset.size);
	}

	internal string[] RosterImages()
	{
		string[] charNames;
		string[] array = ResolveActiveEscortChoiceIds(out charNames);
		for (int i = 0; i < array.Length; i++)
		{
			if (!string.IsNullOrEmpty(array[i]))
			{
				int num = array[i].LastIndexOf('.');
				array[i] = ((num <= 0) ? null : array[i].Substring(0, num));
			}
		}
		return array;
	}

	private static int DeckKey(int x, int z)
	{
		return x * 256 + z;
	}

	private void RegisterStandingDeck(Mesh mesh, Matrix4x4 toStage, bool lower)
	{
		if (!mesh || !mesh.isReadable)
		{
			return;
		}
		Vector3[] vertices = mesh.vertices;
		int[] triangles = mesh.triangles;
		for (int i = 0; i + 2 < triangles.Length; i += 3)
		{
			Vector3 vector = toStage.MultiplyPoint3x4(vertices[triangles[i]]);
			Vector3 vector2 = toStage.MultiplyPoint3x4(vertices[triangles[i + 1]]) - vector;
			Vector3 vector3 = toStage.MultiplyPoint3x4(vertices[triangles[i + 2]]) - vector;
			Vector3 vector4 = Vector3.Cross(vector2, vector3);
			if (Mathf.Abs(vector4.y) < 1E-05f || Mathf.Abs(vector4.normalized.y) < 0.85f)
			{
				continue;
			}
			DeckTriangle item = new DeckTriangle
			{
				A = vector,
				B = vector2,
				C = vector3,
				Inv = -1f / vector4.y
			};
			if (!lower)
			{
				_standingDeck.Add(item);
				continue;
			}
			Vector3 vector5 = Vector3.Min(vector, Vector3.Min(vector + vector2, vector + vector3));
			Vector3 vector6 = Vector3.Max(vector, Vector3.Max(vector + vector2, vector + vector3));
			if (vector6.y < -1.14f || vector5.y > -0.86f || vector6.x < -20f || vector5.x > -8f || vector5.z > 4f || vector6.z < -4f)
			{
				continue;
			}
			for (int j = Mathf.FloorToInt(2f * Mathf.Max(-20f, vector5.x)); j <= Mathf.FloorToInt(2f * Mathf.Min(-8f, vector6.x)); j++)
			{
				for (int k = Mathf.FloorToInt(2f * Mathf.Max(-4f, vector5.z)); k <= Mathf.FloorToInt(2f * Mathf.Min(4f, vector6.z)); k++)
				{
					int key = DeckKey(j, k);
					if (!_lowerDeck.TryGetValue(key, out var value))
					{
						value = (_lowerDeck[key] = new List<DeckTriangle>());
					}
					value.Add(item);
				}
			}
		}
	}

	private float DeckLevel(Vector3 point, float nominal)
	{
		float num = float.NegativeInfinity;
		List<DeckTriangle> value = _standingDeck;
		if (nominal < -0.7f && !_lowerDeck.TryGetValue(DeckKey(Mathf.FloorToInt(point.x * 2f), Mathf.FloorToInt(point.z * 2f)), out value))
		{
			return nominal;
		}
		foreach (DeckTriangle item in value)
		{
			if (item.Height(point, out var y) && Mathf.Abs(y - nominal) < 0.18f && y > num)
			{
				num = y;
			}
		}
		if (!float.IsNegativeInfinity(num))
		{
			return num;
		}
		return nominal;
	}

	private bool FrameResident(SpawnedDollActor actor, Vector3 offset)
	{
		AdjutantGaze sight = actor.Sight;
		if (sight == null || !sight.Left || !sight.Right || !StageRoot)
		{
			return false;
		}
		Transform transform = actor.Root.transform;
		Quaternion quaternion = Quaternion.Inverse(StageRoot.transform.rotation * _bridgeCamLocalRot);
		Vector3 vector = StageRoot.transform.TransformPoint(_bridgeCamLocalPos);
		Vector3 vector2 = quaternion * (transform.position - vector);
		Vector3 vector3 = quaternion * ((sight.Left.position + sight.Right.position) * 0.5f + transform.TransformVector(offset) - transform.position);
		Vector3 vector4 = vector2 + vector3;
		if (vector4.z < 0.1f)
		{
			return false;
		}
		float num = Mathf.Tan(0.5f * _bridgeCamFov * (MathF.PI / 180f));
		float num2 = vector4.y / vector4.z;
		float num3 = Mathf.Clamp(num2, 0.116f * num, 0.37f * num);
		if (Mathf.Abs(num2 - num3) < 1E-05f)
		{
			return false;
		}
		float num4 = vector3.y - num3 * vector3.z;
		if (num4 < 0.1f)
		{
			return false;
		}
		float num5 = Mathf.Clamp((num3 * vector2.z - vector2.y) / num4, 0.9f, 1.055f);
		transform.localScale *= num5;
		sight.LeftRadius *= num5;
		sight.RightRadius *= num5;
		return true;
	}

	private static bool IsBridgeDoll(object character)
	{
		if (character == null)
		{
			return false;
		}
		Type type = character.GetType();
		string text = type.GetField("id", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(character) as string;
		if (!string.IsNullOrWhiteSpace(text) && !text.StartsWith("gfl2.commandermale.", StringComparison.OrdinalIgnoreCase) && !text.StartsWith("gfl2.enemy.", StringComparison.OrdinalIgnoreCase))
		{
			object obj = type.GetField("selfOnly", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(character);
			bool flag = default(bool);
			int num;
			if (obj is bool)
			{
				flag = (bool)obj;
				num = 1;
			}
			else
			{
				num = 0;
			}
			return ((uint)num & (flag ? 1u : 0u)) == 0;
		}
		return false;
	}

	private static string DollChoice(object catalog, string raw, out object character)
	{
		character = null;
		if (catalog == null || string.IsNullOrEmpty(raw) || raw[0] == '$')
		{
			return null;
		}
		Type type = catalog.GetType();
		MethodInfo method = type.GetMethod("FindNonSelfPlayable", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[1] { typeof(string) }, null);
		object obj = ((method != null) ? method.Invoke(catalog, new object[1] { raw }) : (type.GetField("choices", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(catalog) as IDictionary)?[raw]);
		if (obj == null)
		{
			return null;
		}
		object obj2 = obj.GetType().GetField("Character", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj);
		if (!IsBridgeDoll(obj2))
		{
			return null;
		}
		character = obj2;
		return (obj.GetType().GetProperty("Id", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj) as string) ?? raw;
	}

	private static string ResolveAdjutant(object catalog, string raw)
	{
		object character;
		string text = DollChoice(catalog, raw, out character) ?? DollChoice(catalog, "gfl2.groza.cn29186.base.default", out character);
		if (text != null)
		{
			return text;
		}
		if (!(catalog?.GetType().GetField("choices", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(catalog) is IDictionary dictionary))
		{
			return null;
		}
		foreach (DictionaryEntry item in dictionary)
		{
			string text2 = DollChoice(catalog, item.Key as string, out character);
			if (text2 != null)
			{
				return text2;
			}
		}
		return null;
	}

	private static string DollId(object catalog, string choice)
	{
		if (DollChoice(catalog, choice, out var character) == null)
		{
			return null;
		}
		return character.GetType().GetField("id", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(character) as string;
	}

	private static string[] SeatPlan(object catalog, string[] assigned, string portrait)
	{
		string[] array = new string[4];
		string text = DollId(catalog, portrait);
		bool flag = false;
		for (int i = 0; i < 4; i++)
		{
			string text2 = assigned[i];
			if (text2 != null)
			{
				if (text != null && string.Equals(text, DollId(catalog, text2), StringComparison.OrdinalIgnoreCase))
				{
					flag = true;
				}
				else
				{
					array[i] = text2;
				}
			}
		}
		if (flag)
		{
			int num = 0;
			for (int j = 0; j < 4; j++)
			{
				if (array[j] != null)
				{
					array[num++] = array[j];
				}
			}
			while (num < 4)
			{
				array[num++] = null;
			}
		}
		return array;
	}

	public bool Initialize(string pluginDir, ManualLogSource log)
	{
		_log = log;
		_assetsDir = Path.Combine(pluginDir, "Assets");
		string path = Path.Combine(_assetsDir, "bridge_manifest.json");
		string text = Path.Combine(_assetsDir, "bridge_command_room.elmoscn");
		string path2 = Path.Combine(_assetsDir, "gfl2-mainmenu-bridge-shaders.bundle");
		if (!File.Exists(path) || !File.Exists(text) || !File.Exists(path2))
		{
			_log?.LogError("[ElmoMainMenu] Missing bridge 3D assets in " + _assetsDir);
			return false;
		}
		try
		{
			Manifest = JsonConvert.DeserializeObject<BridgeManifest>(File.ReadAllText(path));
			CreateFallbackTextures();
			_shaderBundle = AssetBundle.LoadFromFile(path2);
			if (_shaderBundle != null)
			{
				_ownsShaderBundle = true;
				Shader[] array = _shaderBundle.LoadAllAssets<Shader>();
				foreach (Shader shader in array)
				{
					if (shader != null && !string.IsNullOrEmpty(shader.name))
					{
						_shaders[shader.name] = shader;
					}
				}
			}
			else
			{
				_ownsShaderBundle = false;
				foreach (AssetBundle allLoadedAssetBundle in AssetBundle.GetAllLoadedAssetBundles())
				{
					if (allLoadedAssetBundle == null)
					{
						continue;
					}
					Shader[] array = allLoadedAssetBundle.LoadAllAssets<Shader>();
					foreach (Shader shader2 in array)
					{
						if (shader2 != null && !string.IsNullOrEmpty(shader2.name) && shader2.name.StartsWith("ElmoLounge/", StringComparison.OrdinalIgnoreCase))
						{
							_shaders[shader2.name] = shader2;
						}
					}
					if (_shaders.Count > 0)
					{
						break;
					}
				}
			}
			StageRoot = new GameObject("GFL2_ElmoCommandBridgeStage");
			UnityEngine.Object.DontDestroyOnLoad(StageRoot);
			StageRoot.layer = 28;
			StageRoot.transform.position = ToVec3(Manifest.stageWorldOffset, new Vector3(0f, -450f, 0f));
			BuildCameraAndLighting();
			BuildReflectionProbeComponent();
			EnsureStageRenderTexture();
			LoadBridgeBinaryScene(text);
			BuildSkyDome();
			CalibrateBridgeWindows();
			ApplyDockLighting();
			SetLayerRecursively(StageRoot.transform, 28);
			AttachContact();
			BakeReflectionProbeAndInitPlanarFloor();
			FinalizeStaticBridgeMeshes();
			IsLoaded = true;
			_portraitOwner = this;
			bool flag = _shaders.ContainsKey("ElmoLounge/BridgePostBloom") && _bloomPyramidRts[0] != null;
			bool flag2 = (_hasNativeBc6hProbes && _bridgeProbes.Count > 0) || (_bridgeProbeCubemap != null && _bridgeProbe != null && _bridgeProbe.mode == ReflectionProbeMode.Custom);
			_log?.LogInfo(string.Format("[ElmoMainMenu] Loaded Command Bridge v{0} ({1} meshes, {2} mats, {3} tex, {4} BC6H cubes across {5} probes, {6} live ParticleSystems, {7} planar floor mats, fwdProbe={8}, postBloom={9}).", "2.9.5", _meshes.Count, _materials.Count, _textures.Count, _cubemaps.Count, _bridgeProbes.Count, _vfxParticles.Count, _floorMaterials.Count, flag2, flag));
			return true;
		}
		catch (Exception ex)
		{
			_log?.LogError("[ElmoMainMenu] Failed loading 3D Command Bridge: " + ex);
			return false;
		}
	}

	private void CreateFallbackTextures()
	{
		_whiteTex = MakeSolidTex(Color.white, linear: false);
		_midGreyTex = MakeSolidTex(new Color(0.5f, 0.5f, 0.5f, 0.5f), linear: true);
		_flatBumpTex = MakeSolidTex(new Color(0.5f, 0.5f, 1f, 0.5f), linear: true);
		_softParticleTex = BridgeVfxBuilder.BuildSoftParticleDotTexture();
	}

	private static Texture2D MakeSolidTex(Color c, bool linear)
	{
		Texture2D texture2D = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false, linear);
		texture2D.SetPixels(new Color[4] { c, c, c, c });
		texture2D.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		return texture2D;
	}

	public RenderTexture EnsureStageRenderTexture()
	{
		int b = 0;
		int b2 = 0;
		if (_hostUiCanvas != null)
		{
			Rect pixelRect = _hostUiCanvas.pixelRect;
			if (pixelRect.width >= 640f && pixelRect.height >= 360f)
			{
				b = Mathf.RoundToInt(pixelRect.width);
				b2 = Mathf.RoundToInt(pixelRect.height);
			}
		}
		int num = Mathf.Max(640, Mathf.Max(Screen.width, b));
		int num2 = Mathf.Max(360, Mathf.Max(Screen.height, b2));
		if (_lockedRenderW == 0 || num > _lockedRenderW || num2 > _lockedRenderH)
		{
			_lockedRenderW = Mathf.Max(_lockedRenderW, num);
			_lockedRenderH = Mathf.Max(_lockedRenderH, num2);
			_pendingResizeStableFrames = 0;
		}
		else if ((num < _lockedRenderW || num2 < _lockedRenderH) && (num < _lockedRenderW / 2 || !(Mathf.Abs((float)num / (float)num2 - (float)_lockedRenderW / (float)_lockedRenderH) < 0.03f)))
		{
			if (num == _pendingResizeW && num2 == _pendingResizeH)
			{
				_pendingResizeStableFrames++;
				if (_pendingResizeStableFrames >= 30)
				{
					_lockedRenderW = num;
					_lockedRenderH = num2;
					_pendingResizeStableFrames = 0;
				}
			}
			else
			{
				_pendingResizeW = num;
				_pendingResizeH = num2;
				_pendingResizeStableFrames = 1;
			}
		}
		int num3 = Mathf.Max(640, _lockedRenderW);
		int num4 = Mathf.Max(360, _lockedRenderH);
		ReadStageBudget(out var budget, out var minScale, out var maxScale, num3, num4);
		float num5 = Mathf.Clamp(Mathf.Min((float)SystemInfo.maxTextureSize / (float)Mathf.Max(num3, num4), Mathf.Sqrt(budget / ((float)num3 * (float)num4))), minScale, maxScale);
		int num6 = Mathf.Max(320, Mathf.RoundToInt((float)num3 * num5));
		int num7 = Mathf.Max(180, Mathf.RoundToInt((float)num4 * num5));
		float num8 = ((num5 < 1f) ? num5 : Mathf.Clamp(2688f / (float)num3, 1f, 1.4f));
		Shader value;
		bool flag = !_shaders.TryGetValue("ElmoLounge/BridgePostBloom", out value) || !(value != null) || (_bloomPyramidRts[0] != null && _bloomPyramidRts[0].IsCreated() && _frostedBlurRts[2] != null && _frostedBlurRts[2].IsCreated());
		if (StageRenderTexture != null && StageDisplayTexture != null && StageRenderTexture.width == num6 && StageRenderTexture.height == num7 && StageDisplayTexture.width == num3 && StageDisplayTexture.height == num4 && flag && _afterEverythingCmd != null)
		{
			bool wantAa = WantBridgeAntiAliasing(num3, num4);
			bool aaReady = !wantAa || (_stagePreAaRt != null && _stagePreAaRt.IsCreated() && _stagePreAaRt.width == num3 && _stagePreAaRt.height == num4);
			if (_bridgeAaBuiltActive != wantAa || !aaReady)
			{
				RebuildAfterEverythingResolveCommandBuffer();
			}
			return StageDisplayTexture;
		}
		if (StageCamera != null)
		{
			if (_afterEverythingCmd != null)
			{
				StageCamera.RemoveCommandBuffer(CameraEvent.AfterEverything, _afterEverythingCmd);
			}
			StageCamera.targetTexture = null;
		}
		if (_afterEverythingCmd != null)
		{
			_afterEverythingCmd.Release();
			_afterEverythingCmd = null;
		}
		if (_alphaSealQuadMesh != null)
		{
			UnityEngine.Object.Destroy(_alphaSealQuadMesh);
			_alphaSealQuadMesh = null;
		}
		RenderTexture stageRenderTexture = StageRenderTexture;
		RenderTexture stageDisplayTexture = StageDisplayTexture;
		ReleaseBloomPyramidResources();
		StageRenderTexture = new RenderTexture(num6, num7, 24, RenderTextureFormat.DefaultHDR)
		{
			name = "ElmoBridgeStageHDR_RT",
			antiAliasing = 1,
			useMipMap = false,
			autoGenerateMips = false,
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Bilinear
		};
		StageRenderTexture.Create();
		StageDisplayTexture = new RenderTexture(num3, num4, 0, RenderTextureFormat.ARGB32)
		{
			name = "ElmoBridgeStageOpaqueDisplay_RT",
			antiAliasing = 1,
			useMipMap = false,
			autoGenerateMips = false,
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Bilinear
		};
		StageDisplayTexture.Create();
		if (_shaders.TryGetValue("ElmoLounge/BridgePostBloom", out var value2) && value2 != null)
		{
			int num9 = Mathf.Clamp(Mathf.RoundToInt((float)num3 * num8) / 2, 16, Mathf.Max(16, num6 / 2));
			int num10 = Mathf.Clamp(Mathf.RoundToInt((float)num4 * num8) / 2, 16, Mathf.Max(16, num7 / 2));
			int num11 = Mathf.Max(8, num9 / 2);
			int num12 = Mathf.Max(8, num10 / 2);
			int num13 = Mathf.Max(4, num11 / 2);
			int num14 = Mathf.Max(4, num12 / 2);
			int num15 = Mathf.Max(2, num13 / 2);
			int num16 = Mathf.Max(2, num14 / 2);
			_bloomPyramidRts[0] = CreateBloomRt("ElmoBridgeBloom_Down0", num9, num10);
			_bloomPyramidRts[1] = CreateBloomRt("ElmoBridgeBloom_Down1", num11, num12);
			_bloomPyramidRts[2] = CreateBloomRt("ElmoBridgeBloom_Down2", num13, num14);
			_bloomPyramidRts[3] = CreateBloomRt("ElmoBridgeBloom_Down3", num15, num16);
			_bloomPyramidRts[4] = CreateBloomRt("ElmoBridgeBloom_Up2", num13, num14);
			_bloomPyramidRts[5] = CreateBloomRt("ElmoBridgeBloom_Up1", num11, num12);
			_bloomPyramidRts[6] = CreateBloomRt("ElmoBridgeBloom_Up0", num9, num10);
			_bloomPyramidRts[7] = CreateBloomRt("ElmoBridgeBloom_Down4", Mathf.Max(1, num15 / 2), Mathf.Max(1, num16 / 2));
			_bloomPyramidRts[8] = CreateBloomRt("ElmoBridgeBloom_Up3", num15, num16);
			_frostedBlurRts[0] = CreateFrostedDisplayRt("ElmoBridgeFrosted_Down0", num9, num10);
			_frostedBlurRts[1] = CreateFrostedDisplayRt("ElmoBridgeFrosted_Down1", num11, num12);
			_frostedBlurRts[2] = CreateFrostedDisplayRt("ElmoBridgeFrosted_Blur", num13, num14);
		}
		if (StageCamera != null)
		{
			StageCamera.targetTexture = StageRenderTexture;
			RebuildAfterEverythingResolveCommandBuffer();
		}
		this.OnDisplayTextureChanged?.Invoke(StageDisplayTexture);
		if (stageRenderTexture != null)
		{
			stageRenderTexture.Release();
			UnityEngine.Object.Destroy(stageRenderTexture);
		}
		if (stageDisplayTexture != null)
		{
			stageDisplayTexture.Release();
			UnityEngine.Object.Destroy(stageDisplayTexture);
		}
		return StageDisplayTexture;
	}

	private static RenderTexture CreateBloomRt(string rtName, int rw, int rh)
	{
		RenderTexture renderTexture = new RenderTexture(rw, rh, 0, RenderTextureFormat.DefaultHDR);
		renderTexture.name = rtName;
		renderTexture.antiAliasing = 1;
		renderTexture.useMipMap = false;
		renderTexture.autoGenerateMips = false;
		renderTexture.wrapMode = TextureWrapMode.Clamp;
		renderTexture.filterMode = FilterMode.Bilinear;
		renderTexture.Create();
		return renderTexture;
	}

	private static RenderTexture CreateFrostedDisplayRt(string rtName, int rw, int rh)
	{
		RenderTexture renderTexture = new RenderTexture(rw, rh, 0, RenderTextureFormat.ARGB32);
		renderTexture.name = rtName;
		renderTexture.antiAliasing = 1;
		renderTexture.useMipMap = false;
		renderTexture.autoGenerateMips = false;
		renderTexture.wrapMode = TextureWrapMode.Clamp;
		renderTexture.filterMode = FilterMode.Bilinear;
		renderTexture.Create();
		return renderTexture;
	}

	internal void RefreshAntiAliasingSettings()
	{
		if (StageCamera == null || StageRenderTexture == null || StageDisplayTexture == null)
		{
			return;
		}
		_bridgeAaAllocFailed = false;
		EnsureStageRenderTexture();
	}

	private bool WantBridgeAntiAliasing(int displayW, int displayH)
	{
		if (Plugin.CfgBridgeAntiAliasing != null && !Plugin.CfgBridgeAntiAliasing.Value)
		{
			return false;
		}
		if (_bridgeAaAllocFailed)
		{
			if (displayW == _bridgeAaFailedW && displayH == _bridgeAaFailedH)
			{
				return false;
			}
			_bridgeAaAllocFailed = false;
		}
		EnsureBridgeAaShader();
		return _bridgeAaShader != null;
	}

	private void EnsureBridgeAaShader()
	{
		if (_bridgeAaShaderProbed && _bridgeAaShader != null)
		{
			return;
		}
		if (_bridgeAaShaderProbed)
		{
			return;
		}
		_bridgeAaShaderProbed = true;
		_bridgeAaShader = null;
		Shader shader = Shader.Find("Hidden/PostProcessing/FinalPass");
		if (shader != null && shader.isSupported && shader.passCount >= 1)
		{
			_bridgeAaShader = shader;
		}
	}

	private void EnsureBridgeAaTriangle()
	{
		if (_bridgeAaTriangle != null)
		{
			return;
		}
		_bridgeAaTriangle = new Mesh
		{
			name = "ElmoBridgeAaFullscreenTriangle",
			hideFlags = HideFlags.HideAndDontSave
		};
		_bridgeAaTriangle.vertices = new Vector3[3]
		{
			new Vector3(-1f, -1f, 0f),
			new Vector3(-1f, 3f, 0f),
			new Vector3(3f, -1f, 0f)
		};
		_bridgeAaTriangle.uv = new Vector2[3]
		{
			new Vector2(0f, 0f),
			new Vector2(0f, 2f),
			new Vector2(2f, 0f)
		};
		_bridgeAaTriangle.triangles = new int[3] { 0, 1, 2 };
		_bridgeAaTriangle.UploadMeshData(markNoLongerReadable: true);
	}

	private static void DestroyRtSafely(RenderTexture rt)
	{
		if (rt == null)
		{
			return;
		}
		try
		{
			if (RenderTexture.active == rt)
			{
				RenderTexture.active = null;
			}
			if (rt.IsCreated())
			{
				rt.Release();
			}
			UnityEngine.Object.Destroy(rt);
		}
		catch
		{
		}
	}

	private bool TryPrepareBridgeAntiAliasing(RenderTexture displayRt, out RenderTexture preAaRt, out RenderTexture retiredOld)
	{
		preAaRt = null;
		retiredOld = null;
		if (displayRt == null || !displayRt.IsCreated())
		{
			return false;
		}
		int width = displayRt.width;
		int height = displayRt.height;
		if (!WantBridgeAntiAliasing(width, height))
		{
			retiredOld = _stagePreAaRt;
			_stagePreAaRt = null;
			return false;
		}
		try
		{
			RenderTextureDescriptor descriptor = displayRt.descriptor;
			descriptor.depthBufferBits = 0;
			descriptor.msaaSamples = 1;
			descriptor.useMipMap = false;
			descriptor.autoGenerateMips = false;
			if (_stagePreAaRt != null && _stagePreAaRt.IsCreated() && _stagePreAaRt.width == width && _stagePreAaRt.height == height && _stagePreAaRt.descriptor.Equals(descriptor))
			{
				preAaRt = _stagePreAaRt;
			}
			else
			{
				retiredOld = _stagePreAaRt;
				RenderTexture renderTexture = new RenderTexture(descriptor)
				{
					name = "ElmoBridgeStagePreAA_RT",
					antiAliasing = 1,
					useMipMap = false,
					autoGenerateMips = false,
					wrapMode = TextureWrapMode.Clamp,
					filterMode = FilterMode.Bilinear
				};
				if (!renderTexture.Create() || !renderTexture.IsCreated())
				{
					DestroyRtSafely(renderTexture);
					_stagePreAaRt = null;
					_bridgeAaAllocFailed = true;
					_bridgeAaFailedW = width;
					_bridgeAaFailedH = height;
					_log?.LogWarning($"[ElmoMainMenu] Bridge Pre-AA RT ({width}x{height}) failed to create; keeping non-AA resolve.");
					return false;
				}
				_stagePreAaRt = renderTexture;
				preAaRt = renderTexture;
			}
			EnsureBridgeAaTriangle();
			if (_bridgeAaProps == null)
			{
				_bridgeAaProps = new MaterialPropertyBlock();
			}
			if (_bridgeAaMaterial == null || _bridgeAaMaterial.shader != _bridgeAaShader)
			{
				if (_bridgeAaMaterial != null)
				{
					UnityEngine.Object.Destroy(_bridgeAaMaterial);
				}
				_bridgeAaMaterial = new Material(_bridgeAaShader)
				{
					name = "ElmoBridge.PostFXAA",
					hideFlags = HideFlags.HideAndDontSave
				};
			}
			_bridgeAaMaterial.DisableKeyword("FXAA_LOW");
			_bridgeAaMaterial.DisableKeyword("STEREO_INSTANCING_ENABLED");
			_bridgeAaMaterial.EnableKeyword("FXAA");
			_bridgeAaMaterial.EnableKeyword("FXAA_KEEP_ALPHA");
			return true;
		}
		catch (Exception ex)
		{
			_bridgeAaAllocFailed = true;
			_bridgeAaFailedW = width;
			_bridgeAaFailedH = height;
			_log?.LogWarning("[ElmoMainMenu] Bridge FXAA setup fell back cleanly: " + ex.GetType().Name);
			return false;
		}
	}

	private bool RecordBridgeAntiAliasingPass(CommandBuffer cmd, RenderTexture srcRt, RenderTexture dstRt)
	{
		if (cmd == null || srcRt == null || dstRt == null || !srcRt.IsCreated() || !dstRt.IsCreated() || _bridgeAaMaterial == null || _bridgeAaTriangle == null || ReferenceEquals(srcRt, dstRt) || srcRt.GetInstanceID() == dstRt.GetInstanceID())
		{
			return false;
		}
		int width = dstRt.width;
		int height = dstRt.height;
		if (_bridgeAaProps == null)
		{
			_bridgeAaProps = new MaterialPropertyBlock();
		}
		_bridgeAaProps.Clear();
		_bridgeAaProps.SetTexture(AaMainTexId, srcRt);
		_bridgeAaProps.SetVector(AaMainTexTexelSizeId, new Vector4(1f / (float)Mathf.Max(1, width), 1f / (float)Mathf.Max(1, height), width, height));
		_bridgeAaProps.SetFloat(AaRenderViewportScaleFactorId, 1f);
		_bridgeAaProps.SetVector(AaUvTransformId, SystemInfo.graphicsUVStartsAtTop ? new Vector4(1f, -1f, 0f, 1f) : new Vector4(1f, 1f, 0f, 0f));
		_bridgeAaProps.SetTexture(AaDitheringTexId, _midGreyTex != null ? _midGreyTex : Texture2D.grayTexture);
		_bridgeAaProps.SetVector(AaDitheringCoordsId, Vector4.zero);
		cmd.SetRenderTarget(new RenderTargetIdentifier(dstRt));
		cmd.SetViewport(new Rect(0f, 0f, width, height));
		cmd.DrawMesh(_bridgeAaTriangle, Matrix4x4.identity, _bridgeAaMaterial, 0, 0, _bridgeAaProps);
		if (!_bridgeAaActiveLogged)
		{
			_bridgeAaActiveLogged = true;
			_log?.LogInfo($"[ElmoMainMenu] Bridge anti-aliasing active: FXAA 3.11 Quality ({_bridgeAaShader.name}, pass=0, {width}x{height}).");
		}
		return true;
	}

	private void ReleaseBloomPyramidResources()
	{
		DestroyRtSafely(_stagePreAaRt);
		_stagePreAaRt = null;
		_bridgeAaBuiltActive = false;
		for (int i = 0; i < _bloomMaterials.Count; i++)
		{
			if (_bloomMaterials[i] != null)
			{
				UnityEngine.Object.Destroy(_bloomMaterials[i]);
			}
		}
		_bloomMaterials.Clear();
		for (int j = 0; j < _bloomPyramidRts.Length; j++)
		{
			if (_bloomPyramidRts[j] != null)
			{
				_bloomPyramidRts[j].Release();
				UnityEngine.Object.Destroy(_bloomPyramidRts[j]);
				_bloomPyramidRts[j] = null;
			}
		}
		for (int k = 0; k < _frostedBlurRts.Length; k++)
		{
			if (_frostedBlurRts[k] != null)
			{
				_frostedBlurRts[k].Release();
				UnityEngine.Object.Destroy(_frostedBlurRts[k]);
				_frostedBlurRts[k] = null;
			}
		}
	}

	private Material CreateConfiguredBloomPassMat(Shader bloomShader, string matName, Texture baseTex, Texture secondaryTex, int dstW, int dstH, Vector4 paramsVec)
	{
		Material material = new Material(bloomShader)
		{
			name = matName,
			hideFlags = HideFlags.HideAndDontSave
		};
		material.SetTexture(BaseMapId, baseTex);
		material.SetVector(BaseMapStId, new Vector4(1f / (float)Mathf.Max(1, baseTex.width), 1f / (float)Mathf.Max(1, baseTex.height), 0f, 0f));
		if (secondaryTex != null)
		{
			material.SetTexture(BumpMapId, secondaryTex);
			material.SetVector(BumpMapStId, new Vector4(1f / (float)Mathf.Max(1, secondaryTex.width), 1f / (float)Mathf.Max(1, secondaryTex.height), 0f, 0f));
		}
		else
		{
			material.SetTexture(BumpMapId, _whiteTex);
			material.SetVector(BumpMapStId, new Vector4(1f, 1f, 0f, 0f));
		}
		material.SetTexture(RmoTexId, _whiteTex);
		material.SetTexture(DissolveTexId, _whiteTex);
		material.SetTexture(RampMapId, _whiteTex);
		material.SetVector(FinalTintId, new Vector4(1f / (float)Mathf.Max(1, dstW), 1f / (float)Mathf.Max(1, dstH), 0f, 0f));
		material.SetVector(BaseColorId, paramsVec);
		material.SetFloat(ConcealLerpId, 0f);
		_bloomMaterials.Add(material);
		return material;
	}

	private void RebuildAfterEverythingResolveCommandBuffer()
	{
		if (StageCamera == null || StageRenderTexture == null || StageDisplayTexture == null)
		{
			return;
		}
		if (_alphaSealQuadMesh == null)
		{
			_alphaSealQuadMesh = new Mesh
			{
				name = "ElmoPostProcessQuad",
				hideFlags = HideFlags.HideAndDontSave
			};
			_alphaSealQuadMesh.vertices = new Vector3[4]
			{
				new Vector3(-1.5f, -1.5f, 0f),
				new Vector3(-1.5f, 1.5f, 0f),
				new Vector3(1.5f, 1.5f, 0f),
				new Vector3(1.5f, -1.5f, 0f)
			};
			_alphaSealQuadMesh.normals = new Vector3[4]
			{
				Vector3.back,
				Vector3.back,
				Vector3.back,
				Vector3.back
			};
			_alphaSealQuadMesh.tangents = new Vector4[4]
			{
				new Vector4(1f, 0f, 0f, 1f),
				new Vector4(1f, 0f, 0f, 1f),
				new Vector4(1f, 0f, 0f, 1f),
				new Vector4(1f, 0f, 0f, 1f)
			};
			_alphaSealQuadMesh.colors = new Color[4]
			{
				new Color(0f, 0f, 0f, 1f),
				new Color(0f, 0f, 0f, 1f),
				new Color(0f, 0f, 0f, 1f),
				new Color(0f, 0f, 0f, 1f)
			};
			Vector2[] array = new Vector2[4]
			{
				new Vector2(0f, 0f),
				new Vector2(0f, 1f),
				new Vector2(1f, 1f),
				new Vector2(1f, 0f)
			};
			_alphaSealQuadMesh.uv = array;
			_alphaSealQuadMesh.uv2 = array;
			_alphaSealQuadMesh.uv3 = array;
			_alphaSealQuadMesh.triangles = new int[6] { 0, 1, 2, 0, 2, 3 };
			_alphaSealQuadMesh.UploadMeshData(markNoLongerReadable: true);
		}
		BindContactPass();
		if (_afterEverythingCmd == null)
		{
			_afterEverythingCmd = new CommandBuffer
			{
				name = "ElmoBridge.PostBloomAndOpaqueDisplayRT"
			};
			EnsureProjectionShadow();
			StageCamera.AddCommandBuffer(CameraEvent.AfterEverything, _afterEverythingCmd);
		}
		else
		{
			_afterEverythingCmd.Clear();
		}
		bool useBridgeAa = TryPrepareBridgeAntiAliasing(StageDisplayTexture, out RenderTexture preAaRt, out RenderTexture retiredPreAaRt);
		RenderTexture compositeTarget = useBridgeAa ? preAaRt : StageDisplayTexture;
		_bridgeAaBuiltActive = false;
		if (_shaders.TryGetValue("ElmoLounge/BridgePostBloom", out var value) && value != null && _bloomPyramidRts[0] != null && _bloomPyramidRts[6] != null)
		{
			for (int i = 0; i < _bloomMaterials.Count; i++)
			{
				if (_bloomMaterials[i] != null)
				{
					UnityEngine.Object.Destroy(_bloomMaterials[i]);
				}
			}
			_bloomMaterials.Clear();
			RenderTexture renderTexture = _bloomPyramidRts[7];
			RenderTexture renderTexture2 = _bloomPyramidRts[8];
			RenderTexture renderTexture3 = _bloomPyramidRts[0];
			RenderTexture renderTexture4 = _bloomPyramidRts[1];
			RenderTexture renderTexture5 = _bloomPyramidRts[2];
			RenderTexture renderTexture6 = _bloomPyramidRts[3];
			RenderTexture renderTexture7 = _bloomPyramidRts[4];
			RenderTexture renderTexture8 = _bloomPyramidRts[5];
			RenderTexture renderTexture9 = _bloomPyramidRts[6];
			Matrix4x4 proj = Matrix4x4.Ortho(-1f, 1f, -1f, 1f, -1f, 1f);
			_afterEverythingCmd.SetViewProjectionMatrices(Matrix4x4.identity, proj);
			RenderTexture stageRenderTexture = StageRenderTexture;
			Material material = CreateConfiguredBloomPassMat(value, "Bloom_Prefilter0", stageRenderTexture, null, renderTexture3.width, renderTexture3.height, new Vector4(0.94f, 0.08f, 1f, 1f));
			Material material2 = CreateConfiguredBloomPassMat(value, "Bloom_Down1", renderTexture3, null, renderTexture4.width, renderTexture4.height, Vector4.one);
			Material material3 = CreateConfiguredBloomPassMat(value, "Bloom_Down2", renderTexture4, null, renderTexture5.width, renderTexture5.height, Vector4.one);
			Material material4 = CreateConfiguredBloomPassMat(value, "Bloom_Down3", renderTexture5, null, renderTexture6.width, renderTexture6.height, Vector4.one);
			Material material5 = CreateConfiguredBloomPassMat(value, "Bloom_Down4", renderTexture6, null, renderTexture.width, renderTexture.height, Vector4.one);
			Material material6 = CreateConfiguredBloomPassMat(value, "Bloom_Up3", renderTexture, renderTexture6, renderTexture2.width, renderTexture2.height, new Vector4(0f, 0f, 1.35f, 0.74f));
			Material material7 = CreateConfiguredBloomPassMat(value, "Bloom_Up2", renderTexture2, renderTexture5, renderTexture7.width, renderTexture7.height, new Vector4(0f, 0f, 1.35f, 0.82f));
			Material material8 = CreateConfiguredBloomPassMat(value, "Bloom_Up1", renderTexture7, renderTexture4, renderTexture8.width, renderTexture8.height, new Vector4(0f, 0f, 1.35f, 0.78f));
			Material material9 = CreateConfiguredBloomPassMat(value, "Bloom_Up0", renderTexture8, renderTexture3, renderTexture9.width, renderTexture9.height, new Vector4(0f, 0f, 1.3f, 0.75f));
			Material material10 = CreateConfiguredBloomPassMat(value, "Bloom_CompositeOpaque", stageRenderTexture, renderTexture9, compositeTarget.width, compositeTarget.height, new Vector4(0.94f, 0.08f, 1f, 0.24f));
			_afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(renderTexture3));
			_afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, material, 0, 0);
			_afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(renderTexture4));
			_afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, material2, 0, 1);
			_afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(renderTexture5));
			_afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, material3, 0, 1);
			_afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(renderTexture6));
			_afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, material4, 0, 1);
			_afterEverythingCmd.SetRenderTarget(renderTexture);
			_afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, material5, 0, 1);
			_afterEverythingCmd.SetRenderTarget(renderTexture2);
			_afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, material6, 0, 2);
			_afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(renderTexture7));
			_afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, material7, 0, 2);
			_afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(renderTexture8));
			_afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, material8, 0, 2);
			_afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(renderTexture9));
			_afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, material9, 0, 2);
			_afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(compositeTarget));
			_afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, material10, 0, 3);
			if (_projectionMultiply != null)
			{
				_afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, _projectionMultiply, 0, 2);
			}
			RecordOpticScatter();
			if (useBridgeAa)
			{
				_bridgeAaBuiltActive = RecordBridgeAntiAliasingPass(_afterEverythingCmd, preAaRt, StageDisplayTexture);
				_afterEverythingCmd.SetViewProjectionMatrices(Matrix4x4.identity, proj);
			}
			if (_frostedBlurRts[0] != null && _frostedBlurRts[1] != null && _frostedBlurRts[2] != null)
			{
				RenderTexture renderTexture10 = _frostedBlurRts[0];
				RenderTexture renderTexture11 = _frostedBlurRts[1];
				RenderTexture renderTexture12 = _frostedBlurRts[2];
				Material material11 = CreateConfiguredBloomPassMat(value, "Frosted_Down0", StageDisplayTexture, null, renderTexture10.width, renderTexture10.height, Vector4.one);
				Material material12 = CreateConfiguredBloomPassMat(value, "Frosted_Down1", renderTexture10, null, renderTexture11.width, renderTexture11.height, Vector4.one);
				Material material13 = CreateConfiguredBloomPassMat(value, "Frosted_Blur", renderTexture11, null, renderTexture12.width, renderTexture12.height, Vector4.one);
				_afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(renderTexture10));
				_afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, material11, 0, 1);
				_afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(renderTexture11));
				_afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, material12, 0, 1);
				_afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(renderTexture12));
				_afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, material13, 0, 1);
			}
			if (retiredPreAaRt != null && !ReferenceEquals(retiredPreAaRt, _stagePreAaRt))
			{
				DestroyRtSafely(retiredPreAaRt);
			}
			return;
		}
		if (_alphaSealMat == null)
		{
			Shader shader = Shader.Find("Hidden/Internal-Colored");
			if (shader != null)
			{
				_alphaSealMat = new Material(shader)
				{
					hideFlags = HideFlags.HideAndDontSave
				};
				_alphaSealMat.SetInt("_SrcBlend", 1);
				_alphaSealMat.SetInt("_DstBlend", 1);
				_alphaSealMat.SetInt("_Cull", 0);
				_alphaSealMat.SetInt("_ZWrite", 0);
				_alphaSealMat.SetInt("_ZTest", 8);
				if (_alphaSealMat.HasProperty("_Color"))
				{
					_alphaSealMat.SetColor("_Color", new Color(0f, 0f, 0f, 1f));
				}
			}
		}
		RenderTargetIdentifier source = new RenderTargetIdentifier(StageRenderTexture);
		RenderTargetIdentifier renderTargetIdentifier = new RenderTargetIdentifier(compositeTarget);
		_afterEverythingCmd.Blit(source, renderTargetIdentifier);
		if (_alphaSealMat != null && _alphaSealQuadMesh != null)
		{
			_afterEverythingCmd.SetRenderTarget(renderTargetIdentifier);
			_afterEverythingCmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.Ortho(-1f, 1f, -1f, 1f, -1f, 1f));
			_afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, _alphaSealMat, 0, 0);
		}
		if (useBridgeAa)
		{
			_bridgeAaBuiltActive = RecordBridgeAntiAliasingPass(_afterEverythingCmd, preAaRt, StageDisplayTexture);
		}
		if (retiredPreAaRt != null && !ReferenceEquals(retiredPreAaRt, _stagePreAaRt))
		{
			DestroyRtSafely(retiredPreAaRt);
		}
	}

	internal void UploadLightsToGlobalRegisters(bool includeBoxProjection)
	{
		if (includeBoxProjection)
		{
			GpuLightPos[30] = _boxProjProbePos;
			GpuLightCol[30] = _boxProjMin;
			GpuLightAtten[30] = _boxProjMax;
		}
		else
		{
			GpuLightPos[30] = Vector4.zero;
			GpuLightCol[30] = Vector4.zero;
			GpuLightAtten[30] = Vector4.zero;
		}
		Shader.SetGlobalVector(BridgeCameraLightingGuard.MainLightPosId, MainLightDirVec);
		Shader.SetGlobalVector(BridgeCameraLightingGuard.MainLightColId, MainLightColorVec);
		Shader.SetGlobalVector(BridgeCameraLightingGuard.AddCountId, new Vector4(GpuLightCount, 0f, 0f, 0f));
		Shader.SetGlobalVectorArray(BridgeCameraLightingGuard.AddPosId, GpuLightPos);
		Shader.SetGlobalVectorArray(BridgeCameraLightingGuard.AddColId, GpuLightCol);
		Shader.SetGlobalVectorArray(BridgeCameraLightingGuard.AddAttenId, GpuLightAtten);
		Shader.SetGlobalVectorArray(BridgeCameraLightingGuard.AddSpotId, GpuLightSpot);
	}

	private void BuildCameraAndLighting()
	{
		_bridgeCamLocalPos = ToVec3(Manifest.bridgeCamera?.pos, new Vector3(-2.5268f, 2.0275f, 1.3499f));
		_bridgeCamLocalRot = ToQuat(Manifest.bridgeCamera?.rot, new Quaternion(0.04975f, -0.83724f, 0.10145f, 0.53503f));
		_bridgeCamFov = ((Manifest.bridgeCamera != null) ? Manifest.bridgeCamera.fov : 48.6f);
		_holoTableLocalCenter = ToVec3(Manifest.holoTableCenter, new Vector3(-14.338f, -0.268f, -0.019f));
		_holoCamLocalPos = ToVec3(Manifest.holoTableCamera?.pos, new Vector3(-11.288f, 1.782f, 0.661f));
		Vector3 vector = ToVec3(Manifest.holoTableCamera?.lookAt, new Vector3(-14.518f, -0.288f, -0.379f));
		_holoCamLocalRot = Quaternion.LookRotation((vector - _holoCamLocalPos).normalized, Vector3.up);
		_holoCamFov = ((Manifest.holoTableCamera != null) ? Manifest.holoTableCamera.fov : 42f);
		GameObject gameObject = new GameObject("ElmoBridgeCamera");
		gameObject.transform.SetParent(StageRoot.transform, worldPositionStays: false);
		gameObject.transform.localPosition = _bridgeCamLocalPos;
		gameObject.transform.localRotation = _bridgeCamLocalRot;
		StageCamera = gameObject.AddComponent<Camera>();
		StageCamera.renderingPath = RenderingPath.DeferredShading;
		StageCamera.clearFlags = CameraClearFlags.Color;
		StageCamera.backgroundColor = new Color(0.06f, 0.08f, 0.11f, 1f);
		StageCamera.cullingMask = 268435456;
		StageCamera.fieldOfView = _bridgeCamFov;
		StageCamera.nearClipPlane = 0.3f;
		StageCamera.farClipPlane = 950f;
		StageCamera.allowHDR = true;
		StageCamera.allowMSAA = false;
		StageCamera.depth = -5f;
		gameObject.AddComponent<BridgeCameraLightingGuard>().Owner = this;
		if (Manifest.mainDirectionalLight != null)
		{
			Vector3 normalized = ToVec3(Manifest.mainDirectionalLight.dir, new Vector3(0.7714f, 0.6018f, 0.2067f)).normalized;
			Vector3 vector2 = ToVec3(Manifest.mainDirectionalLight.color, new Vector3(0.94f, 0.95f, 0.95f)) * Manifest.mainDirectionalLight.intensity;
			MainLightDirVec = new Vector4(normalized.x, normalized.y, normalized.z, 1f);
			MainLightColorVec = new Vector4(Mathf.GammaToLinearSpace(vector2.x), Mathf.GammaToLinearSpace(vector2.y), Mathf.GammaToLinearSpace(vector2.z), 1f);
		}
		for (int i = 0; i < 32; i++)
		{
			GpuLightPos[i] = Vector4.zero;
			GpuLightCol[i] = Vector4.zero;
			GpuLightAtten[i] = new Vector4(1f, 0.35f, 0f, 1f);
			GpuLightSpot[i] = new Vector4(0f, -1f, 0f, 1f);
		}
		int num = 0;
		if (Manifest.realtimeLights != null)
		{
			for (int j = 0; j < Manifest.realtimeLights.Count; j++)
			{
				if (num >= 28)
				{
					break;
				}
				BridgeRealtimeLightDef bridgeRealtimeLightDef = Manifest.realtimeLights[j];
				if (bridgeRealtimeLightDef != null && !(bridgeRealtimeLightDef.intensity <= 0.02f) && !(bridgeRealtimeLightDef.range <= 0.2f))
				{
					Vector3 vector3 = StageRoot.transform.TransformPoint(ToVec3(bridgeRealtimeLightDef.pos, Vector3.zero));
					Vector3 direction = ToVec3(bridgeRealtimeLightDef.fwd, Vector3.down);
					Vector3 vector4 = StageRoot.transform.TransformDirection(direction);
					vector4 = ((vector4.sqrMagnitude > 1E-05f) ? vector4.normalized : Vector3.down);
					float value = ((bridgeRealtimeLightDef.color != null && bridgeRealtimeLightDef.color.Length >= 3) ? Mathf.Clamp01(bridgeRealtimeLightDef.color[0]) : 1f);
					float value2 = ((bridgeRealtimeLightDef.color != null && bridgeRealtimeLightDef.color.Length >= 3) ? Mathf.Clamp01(bridgeRealtimeLightDef.color[1]) : 1f);
					float value3 = ((bridgeRealtimeLightDef.color != null && bridgeRealtimeLightDef.color.Length >= 3) ? Mathf.Clamp01(bridgeRealtimeLightDef.color[2]) : 1f);
					float x = Mathf.GammaToLinearSpace(value) * bridgeRealtimeLightDef.intensity * 0.85f;
					float y = Mathf.GammaToLinearSpace(value2) * bridgeRealtimeLightDef.intensity * 0.85f;
					float z = Mathf.GammaToLinearSpace(value3) * bridgeRealtimeLightDef.intensity * 0.85f;
					bool flag = string.Equals(bridgeRealtimeLightDef.type, "spot", StringComparison.OrdinalIgnoreCase);
					float num2 = Mathf.Max(0.35f, bridgeRealtimeLightDef.range);
					float x2 = 1f / (num2 * num2);
					float y2 = ((num2 <= 2.2f) ? 0.16f : 0.34f);
					float num3 = 0f;
					float w = 1f;
					if (flag)
					{
						float f = Mathf.Clamp(bridgeRealtimeLightDef.outerAngle, 12f, 176f) * 0.5f * (MathF.PI / 180f);
						float f2 = Mathf.Clamp(bridgeRealtimeLightDef.innerAngle, 0f, bridgeRealtimeLightDef.outerAngle - 2f) * 0.5f * (MathF.PI / 180f);
						float num4 = Mathf.Cos(f);
						float num5 = Mathf.Cos(f2);
						num3 = 1f / Mathf.Max(num5 - num4, 0.002f);
						w = (0f - num4) * num3;
					}
					GpuLightPos[num] = new Vector4(vector3.x, vector3.y, vector3.z, flag ? 1f : 0f);
					GpuLightCol[num] = new Vector4(x, y, z, 1.05f);
					GpuLightAtten[num] = new Vector4(x2, y2, num3, w);
					GpuLightSpot[num] = new Vector4(vector4.x, vector4.y, vector4.z, 0.86f);
					num++;
				}
			}
		}
		GpuLightCount = num;
	}

	private Cubemap GetOrLoadCubemap(string fileName)
	{
		if (string.IsNullOrEmpty(fileName))
		{
			return null;
		}
		if (_cubemaps.TryGetValue(fileName, out var value))
		{
			return value;
		}
		string path = Path.Combine(_assetsDir, "textures", fileName);
		if (!File.Exists(path))
		{
			return null;
		}
		try
		{
			byte[] array = File.ReadAllBytes(path);
			if (array.Length < 24 || Encoding.ASCII.GetString(array, 0, 8) != "ELMOCUB1")
			{
				return null;
			}
			int num = BitConverter.ToInt32(array, 8);
			TextureFormat textureFormat = (TextureFormat)BitConverter.ToInt32(array, 12);
			int num2 = Mathf.Max(1, BitConverter.ToInt32(array, 16));
			int num3 = BitConverter.ToInt32(array, 20);
			int num4 = array.Length - 24;
			if (num <= 0 || num3 <= 0 || num4 < num3)
			{
				return null;
			}
			Cubemap cubemap = new Cubemap(num, textureFormat, num2)
			{
				name = fileName,
				filterMode = FilterMode.Trilinear,
				wrapMode = TextureWrapMode.Clamp
			};
			int num5 = 24;
			int num6 = 24 + num3;
			for (int i = 0; i < 6; i++)
			{
				for (int j = 0; j < num2; j++)
				{
					int num7 = Mathf.Max(1, num >> j);
					int num8;
					switch (textureFormat)
					{
					case TextureFormat.DXT5:
					case TextureFormat.BC6H:
					case TextureFormat.BC7:
					{
						int num10 = Mathf.Max(1, (num7 + 3) / 4);
						num8 = num10 * num10 * 16;
						break;
					}
					case TextureFormat.DXT1:
					case TextureFormat.BC4:
					{
						int num9 = Mathf.Max(1, (num7 + 3) / 4);
						num8 = num9 * num9 * 8;
						break;
					}
					case TextureFormat.RGBAHalf:
						num8 = num7 * num7 * 8;
						break;
					default:
						num8 = num7 * num7 * 4;
						break;
					}
					if (num5 + num8 > num6)
					{
						UnityEngine.Object.Destroy(cubemap);
						return null;
					}
					cubemap.SetPixelData(array, j, (CubemapFace)i, num5);
					num5 += num8;
				}
			}
			cubemap.Apply(updateMipmaps: false, makeNoLongerReadable: true);
			_cubemaps[fileName] = cubemap;
			return cubemap;
		}
		catch (Exception ex)
		{
			_log?.LogWarning("[ElmoMainMenu] BC6H Cubemap load warning (" + fileName + "): " + ex.Message);
			return null;
		}
	}

	private void BuildReflectionProbeComponent()
	{
		_bridgeProbes.Clear();
		_hasNativeBc6hProbes = false;
		if (Manifest.reflectionProbes != null && Manifest.reflectionProbes.Count > 0)
		{
			GameObject gameObject = new GameObject("ElmoBridgeAuthoredProbes");
			gameObject.layer = 28;
			gameObject.transform.SetParent(StageRoot.transform, worldPositionStays: false);
			for (int i = 0; i < Manifest.reflectionProbes.Count; i++)
			{
				BridgeReflProbeDef bridgeReflProbeDef = Manifest.reflectionProbes[i];
				if (bridgeReflProbeDef != null && !string.IsNullOrEmpty(bridgeReflProbeDef.cubemapFile))
				{
					Cubemap orLoadCubemap = GetOrLoadCubemap(bridgeReflProbeDef.cubemapFile);
					if (!(orLoadCubemap == null))
					{
						GameObject obj = new GameObject(string.IsNullOrEmpty(bridgeReflProbeDef.name) ? $"BridgeProbe_{i}" : bridgeReflProbeDef.name);
						obj.layer = 28;
						obj.transform.SetParent(gameObject.transform, worldPositionStays: false);
						obj.transform.localPosition = ToVec3(bridgeReflProbeDef.pos, new Vector3(-21.74f, 1.72f, -0.27f));
						ReflectionProbe reflectionProbe = obj.AddComponent<ReflectionProbe>();
						reflectionProbe.mode = ReflectionProbeMode.Custom;
						reflectionProbe.customBakedTexture = orLoadCubemap;
						reflectionProbe.cullingMask = 268435456;
						reflectionProbe.hdr = true;
						reflectionProbe.boxProjection = bridgeReflProbeDef.boxProjection;
						reflectionProbe.center = ToVec3(bridgeReflProbeDef.boxOffset, Vector3.zero);
						reflectionProbe.size = ToVec3(bridgeReflProbeDef.boxSize, new Vector3(20f, 6f, 20f));
						reflectionProbe.importance = Mathf.Clamp(bridgeReflProbeDef.importance, 1, 8);
						reflectionProbe.intensity = Mathf.Clamp(bridgeReflProbeDef.intensity, 0.1f, 2.5f);
						_bridgeProbes.Add(reflectionProbe);
					}
				}
			}
			if (_bridgeProbes.Count > 0)
			{
				_hasNativeBc6hProbes = true;
				_bridgeProbe = _bridgeProbes[0];
				_boxProjProbePos = Vector4.zero;
				_boxProjMin = Vector4.zero;
				_boxProjMax = Vector4.zero;
				return;
			}
			UnityEngine.Object.Destroy(gameObject);
		}
		BridgeReflProbeDef bridgeReflProbeDef2 = Manifest.reflectionProbe ?? new BridgeReflProbeDef();
		Vector3 vector = ToVec3(bridgeReflProbeDef2.pos, new Vector3(-21.74f, 1.72f, -0.27f));
		Vector3 vector2 = ToVec3(bridgeReflProbeDef2.boxSize, new Vector3(77.658f, 10f, 30.469f));
		Vector3 vector3 = ToVec3(bridgeReflProbeDef2.boxOffset, new Vector3(-0.802f, 0f, 1.13f));
		GameObject gameObject2 = new GameObject("ElmoBridgeReflectionProbe");
		gameObject2.layer = 28;
		gameObject2.transform.SetParent(StageRoot.transform, worldPositionStays: false);
		gameObject2.transform.localPosition = vector;
		_bridgeProbe = gameObject2.AddComponent<ReflectionProbe>();
		_bridgeProbe.mode = ReflectionProbeMode.Realtime;
		_bridgeProbe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
		_bridgeProbe.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
		_bridgeProbe.clearFlags = ReflectionProbeClearFlags.SolidColor;
		_bridgeProbe.backgroundColor = new Color(0.11f, 0.14f, 0.16f, 1f);
		_bridgeProbe.cullingMask = 268435456;
		_bridgeProbe.nearClipPlane = 0.25f;
		_bridgeProbe.farClipPlane = 920f;
		_bridgeProbe.resolution = 256;
		_bridgeProbe.hdr = true;
		_bridgeProbe.boxProjection = true;
		_bridgeProbe.center = vector3;
		_bridgeProbe.size = vector2;
		_bridgeProbe.intensity = Mathf.Clamp(bridgeReflProbeDef2.intensity * 0.82f, 0.25f, 0.95f);
		Vector3 position = gameObject2.transform.position;
		Vector3 vector4 = vector + vector3;
		Vector3 vector5 = StageRoot.transform.TransformPoint(vector4 - vector2 * 0.5f);
		Vector3 vector6 = StageRoot.transform.TransformPoint(vector4 + vector2 * 0.5f);
		_boxProjProbePos = new Vector4(position.x, position.y, position.z, 1f);
		_boxProjMin = new Vector4(vector5.x, vector5.y, vector5.z, 0f);
		_boxProjMax = new Vector4(vector6.x, vector6.y, vector6.z, 0f);
	}

	private void BakeReflectionProbeAndInitPlanarFloor()
	{
		if (!_hasNativeBc6hProbes && _bridgeProbe != null)
		{
			bool flag = _skyDomeRenderer != null && _skyDomeRenderer.enabled;
			if (_skyDomeRenderer != null)
			{
				_skyDomeRenderer.enabled = false;
			}
			UploadLightsToGlobalRegisters(includeBoxProjection: false);
			bool flag2 = false;
			GameObject gameObject = new GameObject("ElmoBridgeForwardProbeCapture");
			try
			{
				if (_bridgeProbeCubemap == null)
				{
					_bridgeProbeCubemap = new RenderTexture(_bridgeProbe.resolution, _bridgeProbe.resolution, 24, RenderTextureFormat.DefaultHDR)
					{
						name = "ElmoBridge_ForwardSpecCube0",
						dimension = TextureDimension.Cube,
						useMipMap = true,
						autoGenerateMips = false,
						filterMode = FilterMode.Trilinear
					};
					_bridgeProbeCubemap.Create();
				}
				Camera camera = gameObject.AddComponent<Camera>();
				camera.enabled = false;
				camera.transform.position = _bridgeProbe.transform.position;
				camera.nearClipPlane = _bridgeProbe.nearClipPlane;
				camera.farClipPlane = _bridgeProbe.farClipPlane;
				camera.cullingMask = 268435456;
				camera.clearFlags = CameraClearFlags.Color;
				camera.backgroundColor = _bridgeProbe.backgroundColor;
				camera.renderingPath = RenderingPath.Forward;
				camera.allowHDR = true;
				camera.allowMSAA = false;
				if (camera.RenderToCubemap(_bridgeProbeCubemap))
				{
					_bridgeProbeCubemap.GenerateMips();
					_bridgeProbe.mode = ReflectionProbeMode.Custom;
					_bridgeProbe.customBakedTexture = _bridgeProbeCubemap;
					flag2 = true;
				}
			}
			catch (Exception ex)
			{
				_log?.LogWarning("[ElmoMainMenu] Forward ReflectionProbe capture fallback: " + ex.Message);
			}
			finally
			{
				UnityEngine.Object.Destroy(gameObject);
			}
			if (!flag2)
			{
				_bridgeProbe.RenderProbe();
			}
			UploadLightsToGlobalRegisters(includeBoxProjection: true);
			if (_skyDomeRenderer != null)
			{
				_skyDomeRenderer.enabled = flag;
			}
		}
		if (_floorMaterials.Count > 0)
		{
			GameObject gameObject2 = new GameObject("ElmoBridgePlanarReflection");
			gameObject2.layer = 28;
			gameObject2.transform.SetParent(StageRoot.transform, worldPositionStays: false);
			PlanarReflection = gameObject2.AddComponent<BridgePlanarReflection>();
			PlanarReflection.Init(StageRoot.transform, Manifest.planarFloorLocalY, _floorMaterials, _skyDomeRenderer);
			PlanarReflection.BindGlazing(this, _dockPanes);
		}
	}

	private Texture2D GetOrLoadTexture(string fileName)
	{
		if (string.IsNullOrEmpty(fileName))
		{
			return null;
		}
		if (_textures.TryGetValue(fileName, out var value))
		{
			return value;
		}
		string path = Path.Combine(_assetsDir, "textures", fileName);
		if (!File.Exists(path))
		{
			return null;
		}
		try
		{
			using BinaryReader binaryReader = new BinaryReader(File.OpenRead(path));
			byte[] array = binaryReader.ReadBytes(32);
			if (array.Length < 32 || Encoding.ASCII.GetString(array, 0, 8) != "ELMOTEX1")
			{
				return null;
			}
			int width = BitConverter.ToInt32(array, 8);
			int height = BitConverter.ToInt32(array, 12);
			TextureFormat textureFormat = (TextureFormat)BitConverter.ToInt32(array, 16);
			int num = BitConverter.ToInt32(array, 20);
			bool linear = array[24] != 0;
			bool flag = array[25] != 0;
			int size = BitConverter.ToInt32(array, 28);
			Texture2D texture2D = new Texture2D(width, height, textureFormat, num > 1, linear)
			{
				name = fileName,
				wrapMode = (flag ? TextureWrapMode.Clamp : TextureWrapMode.Repeat),
				filterMode = FilterMode.Trilinear,
				anisoLevel = 4
			};
			SceneArrayReader.ReadPixels(binaryReader, texture2D, size);
			texture2D.Apply(updateMipmaps: false, makeNoLongerReadable: true);
			_textures[fileName] = texture2D;
			return texture2D;
		}
		catch (Exception ex)
		{
			_log?.LogWarning("[ElmoMainMenu] Texture load warning (" + fileName + "): " + ex.Message);
			return null;
		}
	}

	private void LoadBridgeBinaryScene(string binPath)
	{
		_finalizeStaticMeshes = new List<Mesh>();
		GameObject gameObject = new GameObject("BridgeArchitecture");
		gameObject.layer = 28;
		gameObject.transform.SetParent(StageRoot.transform, worldPositionStays: false);
		_shaders.TryGetValue("ElmoLounge/RoomBakedGI", out var value);
		if (value == null)
		{
			value = Shader.Find("Standard");
		}
		_shaders.TryGetValue("ElmoLounge/Gfl2VfxAdd", out var value2);
		_shaders.TryGetValue("ElmoLounge/Gfl2VfxAlpha", out var value3);
		if (value2 == null)
		{
			_shaders.TryGetValue("ElmoLounge/RoomAdditive", out value2);
		}
		Vector4 vector = ((Manifest.ambientLinear != null && Manifest.ambientLinear.Length >= 3) ? new Vector4(Manifest.ambientLinear[0], Manifest.ambientLinear[1], Manifest.ambientLinear[2], 0f) : new Vector4(0.2474f, 0.2487f, 0.2342f, 0f));
		float num = Mathf.Clamp(Manifest.exposure, 0.5f, 2.2f);
		float y = StageRoot.transform.position.y + Manifest.planarFloorLocalY;
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (Manifest.exteriorFog?.materialNames != null)
		{
			foreach (string materialName in Manifest.exteriorFog.materialNames)
			{
				if (!string.IsNullOrEmpty(materialName))
				{
					hashSet.Add(materialName);
				}
			}
		}
		float value4 = ((Manifest.exteriorFog != null) ? Mathf.Clamp(Manifest.exteriorFog.amount, 0f, 0.78f) : 0.52f);
		Vector3 vector2 = ToVec3(Manifest.exteriorFog?.colorSrgb, new Vector3(0.76f, 0.85f, 0.84f));
		Vector4 value5 = new Vector4(vector2.x, vector2.y, vector2.z, 0f);
		float num2 = ((Manifest.mainDirectionalLight != null) ? Mathf.Clamp(Manifest.mainDirectionalLight.shadowMaskBoost, 0f, 1.4f) : 0.24f);
		Vector3 vector3 = ToVec3(Manifest.mainDirectionalLight?.color, new Vector3(0.9395f, 0.949f, 0.9486f));
		Vector4 value6 = new Vector4(vector3.x, vector3.y, vector3.z, 1f);
		using FileStream input = new FileStream(binPath, FileMode.Open, FileAccess.Read, FileShare.Read);
		using BinaryReader binaryReader = new BinaryReader(input, Encoding.UTF8);
		string text = Encoding.ASCII.GetString(binaryReader.ReadBytes(10));
		int result;
		int num3 = ((text.StartsWith("LOUNGESCN", StringComparison.Ordinal) && int.TryParse(text.Substring(9), out result)) ? result : 4);
		bool flag = num3 >= 5;
		bool isV = num3 >= 6;
		bool isV2 = num3 >= 7;
		bool flag2 = num3 >= 8;
		uint num4 = binaryReader.ReadUInt32();
		uint num5 = binaryReader.ReadUInt32();
		uint num6 = binaryReader.ReadUInt32();
		uint num7 = binaryReader.ReadUInt32();
		uint num8 = binaryReader.ReadUInt32();
		binaryReader.ReadUInt32();
		binaryReader.ReadUInt32();
		Mesh[] array = new Mesh[num4];
		for (uint num9 = 0u; num9 < num4; num9++)
		{
			string text2 = ReadStr(binaryReader);
			uint num10 = binaryReader.ReadUInt32();
			uint num11 = binaryReader.ReadUInt32();
			Vector3[] vertices = ReadVec3Array(binaryReader, num10);
			Vector3[] normals = ReadVec3Array(binaryReader, num10);
			Vector4[] tangents = ReadVec4Array(binaryReader, num10);
			Color[] colors = ReadColorArray(binaryReader, num10);
			Vector2[] uv = ReadVec2Array(binaryReader, num10);
			Vector2[] uv2 = ReadVec2Array(binaryReader, num10);
			Mesh mesh = new Mesh
			{
				name = text2
			};
			if (num10 > 65535)
			{
				mesh.indexFormat = IndexFormat.UInt32;
			}
			mesh.vertices = vertices;
			mesh.normals = normals;
			mesh.tangents = tangents;
			mesh.colors = colors;
			mesh.uv = uv;
			mesh.uv2 = uv2;
			mesh.subMeshCount = (int)num11;
			for (uint num12 = 0u; num12 < num11; num12++)
			{
				uint count = binaryReader.ReadUInt32();
				mesh.SetTriangles(ReadIntArrayFromUInt32(binaryReader, count), (int)num12, calculateBounds: false);
			}
			mesh.RecalculateBounds();
			array[num9] = mesh;
			_meshes.Add(mesh);
			_finalizeStaticMeshes.Add(mesh);
		}
		Material[] array2 = new Material[num5];
		byte[] array3 = new byte[num5];
		float[] array4 = new float[num5];
		for (uint num13 = 0u; num13 < num5; num13++)
		{
			string item = ReadStr(binaryReader);
			string text3 = ReadStr(binaryReader);
			string fileName = ReadStr(binaryReader);
			string fileName2 = ReadStr(binaryReader);
			string fileName3 = ReadStr(binaryReader);
			string fileName4 = ReadStr(binaryReader);
			byte b = binaryReader.ReadByte();
			byte b2 = binaryReader.ReadByte();
			byte b3 = binaryReader.ReadByte();
			byte b4 = binaryReader.ReadByte();
			Vector4 value7 = ReadVec4(binaryReader);
			Vector4 value8 = ReadVec4(binaryReader);
			Vector4 vector4 = ReadVec4(binaryReader);
			float w = binaryReader.ReadSingle();
			float x = binaryReader.ReadSingle();
			float y2 = binaryReader.ReadSingle();
			float z = binaryReader.ReadSingle();
			float num14 = binaryReader.ReadSingle();
			float w2 = binaryReader.ReadSingle();
			float num15 = binaryReader.ReadSingle();
			float num16 = binaryReader.ReadSingle();
			float x2 = binaryReader.ReadSingle();
			float y3 = binaryReader.ReadSingle();
			byte b5 = (byte)(flag ? binaryReader.ReadByte() : 0);
			if (!_shaders.TryGetValue(text3, out var value9) || value9 == null)
			{
				value9 = value;
			}
			Material material = new Material(value9)
			{
				name = item
			};
			Texture2D orLoadTexture = GetOrLoadTexture(fileName);
			Texture2D orLoadTexture2 = GetOrLoadTexture(fileName2);
			Texture2D orLoadTexture3 = GetOrLoadTexture(fileName3);
			Texture2D orLoadTexture4 = GetOrLoadTexture(fileName4);
			byte b6 = (byte)((b2 != 1 || !(orLoadTexture3 == null)) ? b2 : 0);
			float num17 = 0f;
			switch (b5)
			{
			case 1:
			{
				string fileName8 = ReadStr(binaryReader);
				string fileName9 = ReadStr(binaryReader);
				string fileName10 = ReadStr(binaryReader);
				Vector4 value17 = ReadVec4(binaryReader);
				Vector4 value18 = ReadVec4(binaryReader);
				Vector4 value19 = ReadVec4(binaryReader);
				Vector4 value20 = ReadVec4(binaryReader);
				Vector4 value21 = ReadVec4(binaryReader);
				float value22 = binaryReader.ReadSingle();
				float f = binaryReader.ReadSingle();
				float value23 = binaryReader.ReadSingle();
				float num20 = binaryReader.ReadSingle();
				float value24 = binaryReader.ReadSingle();
				if (flag2)
				{
					ReadStr(binaryReader);
					ReadVec4(binaryReader);
					ReadVec4(binaryReader);
					ReadVec4(binaryReader);
					ReadVec4(binaryReader);
				}
				int num21 = Mathf.RoundToInt(f) & 0x7F;
				material.SetTexture(BaseMapId, (orLoadTexture != null) ? orLoadTexture : _whiteTex);
				material.SetTexture(BumpMapId, GetOrLoadTexture(fileName8) ?? _whiteTex);
				material.SetTexture(RmoTexId, GetOrLoadTexture(fileName9) ?? _whiteTex);
				material.SetTexture(DissolveTexId, GetOrLoadTexture(fileName10) ?? _midGreyTex);
				material.SetTexture(RampMapId, _whiteTex);
				material.SetVector(BaseMapStId, value7);
				material.SetVector(BumpMapStId, value17);
				material.SetVector(RmoTexStId, value18);
				material.SetVector(DissolveTexStId, value19);
				material.SetVector(FinalTintId, value20);
				material.SetVector(AoeSelectColorId, value21);
				material.SetVector(BaseColorId, value8);
				material.SetFloat(EmissiveIntensityId, 1f);
				material.SetFloat(DissolveIntensityId, value22);
				material.SetFloat(EnableHoloScanId, num21);
				material.SetFloat(HoloIntensityId, value23);
				material.SetVector(HoloColorId, Vector4.one);
				material.SetFloat(HoloWidthId, (num20 > 0.05f) ? num20 : 1f);
				material.SetFloat(UseRampMapId, value24);
				Vector3 position = StageRoot.transform.position;
				material.SetVector(TutorialColorId, new Vector4(position.x, position.y, position.z, 0f));
				b6 = 2;
				break;
			}
			case 2:
			{
				string fileName5 = ReadStr(binaryReader);
				string fileName6 = ReadStr(binaryReader);
				string fileName7 = ReadStr(binaryReader);
				Vector4 value11 = ReadVec4(binaryReader);
				Vector4 value12 = ReadVec4(binaryReader);
				Vector4 value13 = ReadVec4(binaryReader);
				Vector4 value14 = ReadVec4(binaryReader);
				Vector4 value15 = ReadVec4(binaryReader);
				float value16 = binaryReader.ReadSingle();
				if (flag2)
				{
					ReadVec4(binaryReader);
					ReadVec4(binaryReader);
					ReadVec4(binaryReader);
				}
				Texture2D orLoadTexture5 = GetOrLoadTexture(fileName5);
				Texture2D orLoadTexture6 = GetOrLoadTexture(fileName6);
				Texture2D orLoadTexture7 = GetOrLoadTexture(fileName7);
				material.SetTexture(BaseMapId, _whiteTex);
				material.SetTexture(BumpMapId, (orLoadTexture5 != null) ? orLoadTexture5 : _flatBumpTex);
				material.SetTexture(RmoTexId, (orLoadTexture6 != null) ? orLoadTexture6 : _whiteTex);
				material.SetTexture(DissolveTexId, (orLoadTexture7 != null) ? orLoadTexture7 : _whiteTex);
				material.SetTexture(RampMapId, _whiteTex);
				material.SetVector(BaseMapStId, value11);
				material.SetVector(RmoTexStId, value12);
				material.SetVector(DissolveTexStId, value13);
				material.SetVector(BaseColorId, value8);
				material.SetVector(AoeSelectColorId, value14);
				material.SetVector(FinalTintId, value15);
				material.SetFloat(UseGiFlattenId, value16);
				material.SetFloat(EmissiveIntensityId, num * num15);
				b6 = 2;
				num17 = 0f;
				break;
			}
			default:
			{
				float x3 = ((b == 3) ? 3f : ((orLoadTexture4 != null) ? ((float)(int)b) : 0f));
				material.SetTexture(BaseMapId, (orLoadTexture != null) ? orLoadTexture : _whiteTex);
				material.SetTexture(BumpMapId, (orLoadTexture2 != null) ? orLoadTexture2 : _flatBumpTex);
				material.SetTexture(RmoTexId, (orLoadTexture3 != null) ? orLoadTexture3 : _whiteTex);
				material.SetTexture(DissolveTexId, _whiteTex);
				material.SetTexture(RampMapId, (orLoadTexture4 != null) ? orLoadTexture4 : _whiteTex);
				float num18 = ((b6 == 0 || b6 == 5) ? 1f : num15);
				Vector4 value10 = ((b6 == 0 || b6 == 5) ? vector : new Vector4(1f, 1f, 0f, 0f));
				material.SetVector(BaseMapStId, value7);
				material.SetVector(RmoTexStId, value10);
				material.SetVector(BumpMapStId, new Vector4(x3, (orLoadTexture2 != null) ? 1f : 0f, (int)b6, (b3 > 0) ? 1f : 0f));
				material.SetVector(BaseColorId, value8);
				material.SetVector(FinalTintId, new Vector4(x, y2, z, w));
				material.SetFloat(EmissiveIntensityId, num * num18);
				material.SetVector(AoeSelectColorId, new Vector4(vector4.x * num14, vector4.y * num14, vector4.z * num14, w2));
				bool num19 = string.Equals(text3, "ElmoLounge/RoomAdditive", StringComparison.OrdinalIgnoreCase);
				if (num19)
				{
					material.SetVector(DissolveTexStId, new Vector4(x2, y3, 0f, 1f));
				}
				else
				{
					num17 = ((num16 > 0.005f) ? num16 : 0f);
					material.SetVector(DissolveTexStId, new Vector4(num17, y, 0.36f, 1f));
				}
				material.SetFloat(DissolveIntensityId, 0f);
				if (b == 3)
				{
					material.SetVector(AoeSelectColorId, new Vector4(vector4.x, vector4.y, vector4.z, w2));
				}
				material.SetFloat(UseRampMapId, (num14 > 0.0001f) ? ((float)(int)b4) : 0f);
				material.SetFloat(UseGiFlattenId, Mathf.Clamp(vector4.w, 0.1f, 1.25f));
				if (num19)
				{
					break;
				}
				if (hashSet.Contains(item))
				{
					material.SetFloat(ConcealLerpId, value4);
					material.SetVector(TutorialColorId, value5);
					material.SetFloat(TutorialId, 0.85f);
					material.SetVector(OnHitColorId, new Vector4(1f, 0.97f, 0.9f, 1f));
					material.SetVector(BaseColorId, new Vector4(1.08f, 1.05f, 0.96f, Mathf.Clamp(value8.w * 0.9f, 0.58f, 0.9f)));
					material.SetFloat(UseRampMapId, 2f);
					material.SetVector(AoeSelectColorId, new Vector4(0.36f, 0.36f, 0.3f, w2));
					break;
				}
				material.SetFloat(ConcealLerpId, 0f);
				switch (b6)
				{
				case 1:
					material.SetFloat(TutorialId, num2);
					material.SetVector(OnHitColorId, value6);
					break;
				case 0:
					material.SetFloat(TutorialId, num2 * 0.32f);
					material.SetVector(OnHitColorId, value6);
					break;
				}
				break;
			}
			}
			array2[num13] = material;
			array3[num13] = b6;
			array4[num13] = num17;
			_materials.Add(material);
			if (num17 > 0.005f)
			{
				_floorMaterials.Add(new BridgeFloorMaterialEntry
				{
					Mat = material,
					Weight = num17
				});
			}
		}
		Transform transform = ((!_hasNativeBc6hProbes && _bridgeProbe != null) ? _bridgeProbe.transform : null);
		bool flag3 = BuildMeasuredTable(gameObject.transform);
		Dictionary<string, Material> dictionary = new Dictionary<string, Material>();
		for (uint num22 = 0u; num22 < num6; num22++)
		{
			string text4 = ReadStr(binaryReader);
			string text5 = ReadStr(binaryReader);
			int num23 = binaryReader.ReadInt32();
			Vector3 localPosition = ReadVec3(binaryReader);
			Quaternion localRotation = new Quaternion(binaryReader.ReadSingle(), binaryReader.ReadSingle(), binaryReader.ReadSingle(), binaryReader.ReadSingle());
			Vector3 localScale = ReadVec3(binaryReader);
			Vector4 vector5 = ReadVec4(binaryReader);
			uint num24 = binaryReader.ReadUInt32();
			int[] array5 = new int[num24];
			for (uint num25 = 0u; num25 < num24; num25++)
			{
				array5[num25] = binaryReader.ReadInt32();
			}
			if (num23 < 0 || num23 >= array.Length || (flag3 && (text5 == "HOLO_NATIVE_3D_TERRAIN" || text5 == "HOLO_NATIVE_CONTOUR_TERRAIN")))
			{
				continue;
			}
			bool flag4 = text5 != null && text5.IndexOf("HOLO_", StringComparison.OrdinalIgnoreCase) >= 0;
			GameObject gameObject2 = new GameObject(text4);
			gameObject2.layer = 28;
			gameObject2.transform.SetParent(gameObject.transform, worldPositionStays: false);
			gameObject2.transform.localPosition = localPosition;
			gameObject2.transform.localRotation = localRotation;
			gameObject2.transform.localScale = localScale;
			MeshFilter meshFilter = gameObject2.AddComponent<MeshFilter>();
			meshFilter.sharedMesh = array[num23];
			if (text4.EndsWith("s_Aimo_floor_03a", StringComparison.OrdinalIgnoreCase) || text4.EndsWith("s_Aimo_floor_01", StringComparison.OrdinalIgnoreCase))
			{
				RegisterStandingDeck(meshFilter.sharedMesh, StageRoot.transform.worldToLocalMatrix * gameObject2.transform.localToWorldMatrix, text4.EndsWith("floor_01", StringComparison.OrdinalIgnoreCase));
			}
			MeshRenderer meshRenderer = gameObject2.AddComponent<MeshRenderer>();
			meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
			meshRenderer.receiveShadows = false;
			meshRenderer.lightProbeUsage = LightProbeUsage.Off;
			meshRenderer.reflectionProbeUsage = ((!flag4) ? ReflectionProbeUsage.BlendProbes : ReflectionProbeUsage.Off);
			if (!flag4 && transform != null)
			{
				meshRenderer.probeAnchor = transform;
			}
			Material[] array6 = new Material[num24];
			bool flag5 = num24 != 0;
			for (uint num26 = 0u; num26 < num24; num26++)
			{
				int num27 = array5[num26];
				if (num27 < 0 || num27 >= array2.Length)
				{
					continue;
				}
				Material material2 = array2[num27];
				if (!string.Equals(material2.name, "Default-Material", StringComparison.OrdinalIgnoreCase))
				{
					flag5 = false;
				}
				byte b7 = array3[num27];
				if (b7 == 1 && (Mathf.Abs(vector5.x - 1f) > 0.0001f || Mathf.Abs(vector5.y - 1f) > 0.0001f || Mathf.Abs(vector5.z) > 0.0001f || Mathf.Abs(vector5.w) > 0.0001f))
				{
					string key = num27 + "_" + vector5.ToString("F5");
					if (!dictionary.TryGetValue(key, out var value25))
					{
						value25 = new Material(material2);
						value25.SetVector(RmoTexStId, vector5);
						dictionary[key] = value25;
						_materials.Add(value25);
						if (array4[num27] > 0.005f)
						{
							_floorMaterials.Add(new BridgeFloorMaterialEntry
							{
								Mat = value25,
								Weight = array4[num27]
							});
						}
					}
					array6[num26] = value25;
				}
				else if (b7 == 0 && vector5.w == 0f && vector5.x + vector5.y + vector5.z > 0.05f)
				{
					Vector4 vector6 = material2.GetVector(RmoTexStId);
					if ((vector5 - vector6).sqrMagnitude > 1E-05f)
					{
						string key2 = num27 + "_amb_" + vector5.ToString("F4");
						if (!dictionary.TryGetValue(key2, out var value26))
						{
							value26 = new Material(material2);
							value26.SetVector(RmoTexStId, vector5);
							dictionary[key2] = value26;
							_materials.Add(value26);
						}
						array6[num26] = value26;
					}
					else
					{
						array6[num26] = material2;
					}
				}
				else
				{
					array6[num26] = material2;
				}
			}
			if (flag5)
			{
				meshFilter.sharedMesh = null;
				UnityEngine.Object.Destroy(gameObject2);
			}
			else
			{
				meshRenderer.sharedMaterials = array6;
			}
		}
		ApplySurfaceBindings(gameObject.transform, array);
		BuildDinergate(gameObject.transform);
		for (uint num28 = 0u; num28 < num7; num28++)
		{
			string text6 = ReadStr(binaryReader);
			Vector3 localPosition2 = ReadVec3(binaryReader);
			Quaternion localRotation2 = new Quaternion(binaryReader.ReadSingle(), binaryReader.ReadSingle(), binaryReader.ReadSingle(), binaryReader.ReadSingle());
			Vector3 size = ReadVec3(binaryReader);
			GameObject obj = new GameObject(text6);
			obj.layer = 28;
			obj.transform.SetParent(gameObject.transform, worldPositionStays: false);
			obj.transform.localPosition = localPosition2;
			obj.transform.localRotation = localRotation2;
			BoxCollider boxCollider = obj.AddComponent<BoxCollider>();
			boxCollider.size = size;
			if (text6 == "HOLO_SANDTABLE_CLICK_BOX")
			{
				_holoClickCollider = boxCollider;
			}
		}
		if (num8 == 0)
		{
			return;
		}
		GameObject gameObject3 = new GameObject("BridgeNativeVfxRoot");
		gameObject3.layer = 28;
		gameObject3.transform.SetParent(gameObject.transform, worldPositionStays: false);
		List<BridgeVfxSpec> list = BridgeVfxBuilder.ReadVfxSpecs(binaryReader, num8, flag, isV, isV2, flag2);
		Vector3 position2 = StageRoot.transform.position;
		for (int i = 0; i < list.Count; i++)
		{
			if (!flag3 || !IsLegacyTableEffect(list[i]))
			{
				try
				{
					var emitter = BridgeVfxBuilder.SpawnVfx(gameObject3.transform, list[i], array, GetOrLoadTexture, _softParticleTex, _whiteTex, _midGreyTex, value2, value3, _materials, position2, ref _localCardQuad);
					if (emitter) _vfxParticles.Add(emitter);
				}
				catch (Exception ex)
				{
					_log?.LogWarning("[Bridge] Skipped effect " + list[i]?.Name + " (" + ex.Message + ")");
				}
			}
		}
	}

	private void BuildSkyDome()
	{
		Texture2D orLoadTexture = GetOrLoadTexture(Manifest.skybox?.texFile);
		if (!(orLoadTexture == null))
		{
			GameObject gameObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
			gameObject.name = "ElmoBridgeSkyDome";
			UnityEngine.Object.Destroy(gameObject.GetComponent<Collider>());
			gameObject.layer = 28;
			gameObject.transform.SetParent(StageRoot.transform, worldPositionStays: false);
			gameObject.transform.localPosition = Vector3.zero;
			gameObject.transform.localScale = new Vector3(-900f, 900f, 900f);
			Material material;
			if (_shaders.TryGetValue("ElmoLounge/Gfl2Skybox", out var value) && value != null)
			{
				material = new Material(value)
				{
					name = "ElmoBridgeSky"
				};
				material.SetTexture(BaseMapId, orLoadTexture);
				BridgeSkyboxDef skybox = Manifest.skybox;
				float[] array = ((skybox.tint != null && skybox.tint.Length >= 3) ? skybox.tint : new float[4] { 0.9002f, 0.9098f, 0.8431f, 1f });
				float[] array2 = ((skybox.fogColor != null && skybox.fogColor.Length >= 4) ? skybox.fogColor : new float[4] { 1f, 0.9978f, 0.8868f, 0.94f });
				float x = skybox.rotation * (MathF.PI / 180f);
				float w = Mathf.Clamp(skybox.exposure, 0.5f, 3.4f);
				material.SetVector(BaseColorId, new Vector4(array[0], array[1], array[2], 1f));
				material.SetVector(AoeSelectColorId, new Vector4(array2[0], array2[1], array2[2], array2[3]));
				material.SetVector(FinalTintId, new Vector4(x, skybox.fogMinAngle, skybox.fogMaxAngle, w));
			}
			else
			{
				material = new Material(Shader.Find("Unlit/Texture"))
				{
					mainTexture = orLoadTexture
				};
			}
			_materials.Add(material);
			_skyDomeRenderer = gameObject.GetComponent<MeshRenderer>();
			_skyDomeRenderer.sharedMaterial = material;
			_skyDomeRenderer.shadowCastingMode = ShadowCastingMode.Off;
			_skyDomeRenderer.receiveShadows = false;
		}
	}

	public Vector2 ProjectBeaconToViewport01(string locationId, Vector2 fallback01)
	{
		if (StageCamera == null || StageRoot == null)
		{
			return fallback01;
		}
		if (_sectorTableLocalOffsets.TryGetValue(locationId, out var value))
		{
			Vector3 position = StageRoot.transform.TransformPoint(value);
			Vector3 vector = StageCamera.WorldToViewportPoint(position);
			if (vector.z > 0.05f)
			{
				return new Vector2(vector.x, vector.y);
			}
		}
		return fallback01;
	}

	public Vector2 ProjectHoloTableCenterToViewport01()
	{
		if (StageCamera == null || StageRoot == null)
		{
			return new Vector2(0.62f, 0.46f);
		}
		Vector3 position = StageRoot.transform.TransformPoint(RegionPoint(new Vector2(0.5f, 0.5f)));
		Vector3 vector = StageCamera.WorldToViewportPoint(position);
		if (!(vector.z > 0.1f))
		{
			return new Vector2(0.62f, 0.46f);
		}
		return new Vector2(vector.x, vector.y);
	}

	private void ReleaseHiddenPortrait()
	{
		if ((bool)StageCamera && StageCamera.enabled)
		{
			return;
		}
		Assembly assembly = _daType?.Assembly;
		if (assembly != null && (object)StageCamera != null)
		{
			object[] parameters = new object[1] { StageCamera };
			try
			{
				assembly.GetType("Gfl2.Destroyer.Rendering.NativeLibrary")?.GetMethod("ReleaseSharedCamera", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.Invoke(null, parameters);
			}
			catch (Exception ex)
			{
				_log?.LogWarning("[Bridge] Optional wardrobe NativeLibrary camera release: " + ex.GetBaseException().Message);
			}
			try
			{
				assembly.GetType("Gfl2.Destroyer.PreviewResources")?.GetMethod("UnregisterCamera", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.Invoke(null, parameters);
			}
			catch (Exception ex2)
			{
				_log?.LogWarning("[Bridge] Optional wardrobe PreviewResources camera release: " + ex2.GetBaseException().Message);
			}
		}
		ReleaseContact();
		DropProjectionTexture(ref _casterMask);
		DropProjectionTexture(ref _receiverMask);
		_projectionCommand?.Clear();
		if (_projectionMultiply != null)
		{
			_projectionMultiply.SetTexture(BaseMapId, Texture2D.blackTexture);
		}
		if ((bool)PlanarReflection)
		{
			PlanarReflection.ReleaseHiddenTargets();
		}
		if (_afterEverythingCmd != null)
		{
			if ((bool)StageCamera)
			{
				StageCamera.RemoveCommandBuffer(CameraEvent.AfterEverything, _afterEverythingCmd);
			}
			_afterEverythingCmd.Release();
			_afterEverythingCmd = null;
		}
		ReleaseBloomPyramidResources();
		if ((bool)StageRenderTexture)
		{
			if ((bool)StageCamera && StageCamera.targetTexture == StageRenderTexture)
			{
				StageCamera.targetTexture = null;
			}
			if (RenderTexture.active == StageRenderTexture)
			{
				RenderTexture.active = null;
			}
			if (StageRenderTexture.IsCreated())
			{
				StageRenderTexture.Release();
			}
		}
	}

	private void StopBridgeParticles()
	{
		foreach (var system in _vfxParticles)
		{
			if (system) system.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
		}
	}

	public void ReleaseForRaid()
	{
		DropFace();
		StopBridgeParticles();
		if ((bool)StageCamera && StageCamera.enabled)
		{
			StageCamera.enabled = false;
		}
		if ((bool)StageRoot && StageRoot.activeSelf)
		{
			StageRoot.SetActive(value: false);
		}
		ReleaseHiddenPortrait();
		if ((bool)StageDisplayTexture)
		{
			if (RenderTexture.active == StageDisplayTexture)
			{
				RenderTexture.active = null;
			}
			StageDisplayTexture.Release();
			UnityEngine.Object.Destroy(StageDisplayTexture);
			StageDisplayTexture = null;
		}
		if (_portraitOwner == this)
		{
			_litSubject = null;
		}
		if (_adjutantActor != null)
		{
			_adjutantActor.DestroyActor();
			_adjutantActor = null;
		}
		for (int i = 0; i < _escortActors.Length; i++)
		{
			if (_escortActors[i] != null)
			{
				_escortActors[i].DestroyActor();
				_escortActors[i] = null;
			}
		}
		_projectionActor = null;
		_projectionSurfaces.Clear();
		_nextActorSyncTime = 0f;
	}

	public void SetStageVisible(bool visible, Canvas hostUiCanvas)
	{
		if (!visible && FaceBusy)
		{
			EndFace(complete: false);
		}
		if (hostUiCanvas != null)
		{
			_hostUiCanvas = hostUiCanvas;
		}
		if (!IsLoaded || StageRoot == null || StageCamera == null)
		{
			return;
		}
		if (visible)
		{
			EnsureStageRenderTexture();
			if ((bool)StageRenderTexture && !StageRenderTexture.IsCreated())
			{
				StageRenderTexture.Create();
			}
			if ((bool)StageRenderTexture && StageCamera.targetTexture != StageRenderTexture)
			{
				StageCamera.targetTexture = StageRenderTexture;
			}
			AttachContact();
			if (_afterEverythingCmd == null)
			{
				RebuildAfterEverythingResolveCommandBuffer();
			}
		}
		bool activeSelf = StageRoot.activeSelf;
		if (activeSelf != visible)
		{
			StageRoot.SetActive(visible);
		}
		if (StageCamera.enabled != visible)
		{
			StageCamera.enabled = visible;
		}
		if (!visible && (activeSelf || (bool)StageCamera.targetTexture || ((bool)StageRenderTexture && StageRenderTexture.IsCreated()) || _bloomPyramidRts[0] != null || _frostedBlurRts[2] != null))
		{
			ReleaseHiddenPortrait();
		}
		if (visible && !activeSelf)
		{
			if (_adjutantActor == null)
			{
				_nextActorSyncTime = Time.unscaledTime + 1.5f;
				SyncBridgeDollsWithWardrobe();
			}
			for (int i = 0; i < _vfxParticles.Count; i++)
			{
				ParticleSystem particleSystem = _vfxParticles[i];
				if (particleSystem != null && !particleSystem.isPlaying)
				{
					particleSystem.Play(withChildren: true);
				}
			}
		}
		if (!visible && (IsHoloModeTarget || HoloFlightProgress > 0f))
		{
			FlyBackToBridge();
			HoloFlightProgress = 0f;
			ApplyCameraBlend(0f);
		}
	}

	public void FlyToHoloTable()
	{
		if (!IsHoloModeTarget)
		{
			IsHoloModeTarget = true;
			ElmoMainMenuApi.NotifyHoloMapMode(active: true);
		}
	}

	public void FlyBackToBridge()
	{
		if (IsHoloModeTarget)
		{
			IsHoloModeTarget = false;
			ElmoMainMenuApi.NotifyHoloMapMode(active: false);
		}
	}

	public bool HitSandtable(Vector2 vp)
	{
		if (StageCamera == null || _holoClickCollider == null || !IsLoaded)
		{
			return false;
		}
		RaycastHit hitInfo;
		return _holoClickCollider.Raycast(StageCamera.ViewportPointToRay(vp), out hitInfo, 40f);
	}

	private void Update()
	{
		if (IsLoaded && !(StageRoot == null) && StageRoot.activeInHierarchy && !(StageCamera == null))
		{
			EnsureStageRenderTexture();
			float num = (IsHoloModeTarget ? 1f : 0f);
			if (!Mathf.Approximately(HoloFlightProgress, num))
			{
				HoloFlightProgress = Mathf.MoveTowards(HoloFlightProgress, num, Time.unscaledDeltaTime / 0.78f);
			}
			ApplyCameraBlend(HoloFlightProgress);
			TickMeasuredTable();
			TickChartLight();
			TickDinergate();
			UpdateOpticScatter();
			if (Time.unscaledTime >= _nextActorSyncTime)
			{
				_nextActorSyncTime = Time.unscaledTime + 1.5f;
				SyncBridgeDollsWithWardrobe();
			}
		}
	}

	private static void EnsurePerfProfileProps()
	{
		if (_perfProfileResolved)
		{
			return;
		}
		_perfProfileResolved = true;
		try
		{
			Type type = Type.GetType("Gfl2.Destroyer.PerformanceProfile, DestroyerAppearance", throwOnError: false);
			if (type == null)
			{
				Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
				for (int i = 0; i < assemblies.Length; i++)
				{
					type = assemblies[i].GetType("Gfl2.Destroyer.PerformanceProfile", throwOnError: false);
					if (type != null)
					{
						break;
					}
				}
			}
			if (type != null)
			{
				_piPerfInit = type.GetProperty("Initialized", BindingFlags.Static | BindingFlags.Public);
				_piPerfGen = type.GetProperty("Generation", BindingFlags.Static | BindingFlags.Public);
				_piResolvedTier = type.GetProperty("ResolvedTier", BindingFlags.Static | BindingFlags.Public);
				_piStageMaxPixels = type.GetProperty("StageMaxPixels", BindingFlags.Static | BindingFlags.Public);
				_piStageMinScale = type.GetProperty("StageMinScale", BindingFlags.Static | BindingFlags.Public);
				_piStageMaxScale = type.GetProperty("StageMaxScale", BindingFlags.Static | BindingFlags.Public);
				_piBridgePhysMode = type.GetProperty("BridgePhysicsMode", BindingFlags.Static | BindingFlags.Public);
			}
		}
		catch
		{
		}
	}

	private static bool IsPerfProfileReady()
	{
		EnsurePerfProfileProps();
		try
		{
			if (_piPerfInit != null && (bool)_piPerfInit.GetValue(null, null))
			{
				int num = ((_piPerfGen != null) ? ((int)_piPerfGen.GetValue(null, null)) : 0);
				if (num != _cachedPerfGen || _cachedPerfGen < 0)
				{
					if (_piResolvedTier != null)
					{
						object tierVal = _piResolvedTier.GetValue(null, null);
						if (tierVal != null)
						{
							_cachedResolvedTier = Convert.ToInt32(tierVal);
						}
					}
					if (_piStageMaxPixels != null)
					{
						_cachedStageMaxPixels = (float)_piStageMaxPixels.GetValue(null, null);
					}
					if (_piStageMinScale != null)
					{
						_cachedStageMinScale = (float)_piStageMinScale.GetValue(null, null);
					}
					if (_piStageMaxScale != null)
					{
						_cachedStageMaxScale = (float)_piStageMaxScale.GetValue(null, null);
					}
					if (_piBridgePhysMode != null)
					{
						_cachedBridgePhysMode = (int)_piBridgePhysMode.GetValue(null, null);
					}
					_cachedPerfGen = num;
				}
				return true;
			}
		}
		catch
		{
		}
		if (!_perfFallbackLogged)
		{
			_perfFallbackLogged = true;
			Plugin.Log?.LogInfo("[BridgeSceneStage] PerformanceProfile unavailable; using unified VRAM fallback thresholds (7168/11264/15000 MiB).");
		}
		return false;
	}

	private void ReadStageBudget(out float budget, out float minScale, out float maxScale, int displayW, int displayH)
	{
		bool perfReady = IsPerfProfileReady() && _piStageMaxPixels != null && _piStageMinScale != null && _piStageMaxScale != null;
		if (perfReady)
		{
			budget = _cachedStageMaxPixels;
			minScale = _cachedStageMinScale;
			maxScale = _cachedStageMaxScale;
		}
		else
		{
			int graphicsMemorySize = SystemInfo.graphicsMemorySize;
			if (graphicsMemorySize >= 15000 && (Screen.width >= 3200 || Screen.height >= 1800))
			{
				budget = 8294400f;
				minScale = 1f;
				maxScale = 1.5f;
			}
			else if (graphicsMemorySize >= 11264)
			{
				budget = 3686400f;
				minScale = 0.75f;
				maxScale = 1f;
			}
			else
			{
				budget = 2073600f;
				minScale = 0.5f;
				maxScale = 1f;
			}
		}
		if (Plugin.CfgBridgeHighTierSupersampling == null || Plugin.CfgBridgeHighTierSupersampling.Value)
		{
			bool upgraded = false;
			if (perfReady && _cachedResolvedTier > 0)
			{
				if (_cachedResolvedTier == 4)
				{
					if (budget < 12960000f) { budget = 12960000f; upgraded = true; }
					if (maxScale < 1.25f) { maxScale = 1.25f; upgraded = true; }
				}
				else if (_cachedResolvedTier == 3)
				{
					if (budget < 5760000f) { budget = 5760000f; upgraded = true; }
					if (maxScale < 1.25f) { maxScale = 1.25f; upgraded = true; }
				}
			}
			else
			{
				if (Mathf.Approximately(budget, 8294400f))
				{
					budget = 12960000f;
					if (maxScale < 1.25f) maxScale = 1.25f;
					upgraded = true;
				}
				else if (Mathf.Approximately(budget, 3686400f))
				{
					budget = 5760000f;
					if (maxScale < 1.25f) maxScale = 1.25f;
					upgraded = true;
				}
			}
			if (upgraded && !_bridgeSsaaLogged)
			{
				_bridgeSsaaLogged = true;
				_log?.LogInfo($"[ElmoMainMenu] Bridge high-tier SSAA active: StageMaxPixels={budget:F0}, maxScale={maxScale:F2}.");
			}
		}
		int maxTex = SystemInfo.maxTextureSize;
		if (maxTex > 0 && displayW > 0 && displayH > 0 && budget > 0f)
		{
			float hardCap = Mathf.Min((float)maxTex / (float)Mathf.Max(displayW, displayH), Mathf.Sqrt(budget / ((float)displayW * (float)displayH)));
			long maxPx = (long)Math.Floor(budget);
			for (int step = 0; step < 4 && hardCap > 0.05f; step++)
			{
				int rw = Mathf.RoundToInt((float)displayW * hardCap);
				int rh = Mathf.RoundToInt((float)displayH * hardCap);
				if (rw <= maxTex && rh <= maxTex && (long)rw * (long)rh <= maxPx)
				{
					break;
				}
				hardCap -= 0.0005f;
			}
			if (maxScale > hardCap) maxScale = hardCap;
			if (minScale > hardCap) minScale = hardCap;
			if (minScale > maxScale) minScale = maxScale;
		}
	}

	private static int ReadBridgePhysicsMode()
	{
		if (IsPerfProfileReady() && _piBridgePhysMode != null)
		{
			return _cachedBridgePhysMode;
		}
		int graphicsMemorySize = SystemInfo.graphicsMemorySize;
		if (graphicsMemorySize <= 0 || graphicsMemorySize < 7168)
		{
			return 2;
		}
		if (graphicsMemorySize < 15000 || (Screen.width < 3200 && Screen.height < 1800))
		{
			return 1;
		}
		return 0;
	}

	private void LateUpdate()
	{
		if (IsLoaded && !(StageRoot == null) && StageRoot.activeInHierarchy)
		{
			_take?.Unapply();
			RestorePanelPose();
			RestoreAdjutantGaze();
			RestoreStance();
			int num = ReadBridgePhysicsMode();
			_adjutantActor?.SetResidentSkin(NaturalStandingEnabled && ResidentMotionEnabled && _adjutantActor.Resident != null);
			_adjutantActor?.StepPose(!FaceBusy && num >= 2);
			if (NaturalStandingEnabled && ResidentMotionEnabled && _adjutantActor?.Resident != null)
			{
				_adjutantActor.Resident.Apply(_adjutantActor, Time.unscaledDeltaTime);
			}
			else
			{
				ApplyStandingPose();
			}
			ApplyAdjutantGaze();
			PlaceStrands(_adjutantActor);
			if (!ResidentMotionEnabled || _adjutantActor?.Resident == null)
			{
				SettleHangingPanels();
			}
			if (FaceBusy)
			{
				UpdateFace(Mathf.Min(0.12f, Time.unscaledDeltaTime));
			}
			TickProjectionShadow();
			_rosterSeconds += Mathf.Min(0.1f, Time.unscaledDeltaTime);
			for (int i = 0; i < _escortActors.Length; i++)
			{
				TickCrew(_escortActors[i], num >= 2, num == 1);
			}
		}
	}

	private void ApplyCameraBlend(float tRaw)
	{
		float num = ((tRaw < 0.5f) ? (4f * tRaw * tRaw * tRaw) : (1f - Mathf.Pow(-2f * tRaw + 2f, 3f) * 0.5f));
		Vector3 bridgeCamLocalPos = _bridgeCamLocalPos;
		Vector3 holoCamLocalPos = _holoCamLocalPos;
		Vector3 vector = Vector3.Lerp(bridgeCamLocalPos, holoCamLocalPos, 0.48f) + new Vector3(0f, 0.82f, -0.35f);
		if (Plugin.CfgCameraBreathing != null && Plugin.CfgCameraBreathing.Value && num < 0.99f)
		{
			float unscaledTime = Time.unscaledTime;
			Vector3 vector2 = new Vector3(Mathf.Sin(unscaledTime * 0.65f) * 0.01f, Mathf.Sin(unscaledTime * 1.15f) * 0.008f, Mathf.Cos(unscaledTime * 0.52f) * 0.01f);
			float b = Mathf.Tan(0.5f * _bridgeCamFov * (MathF.PI / 180f)) / Mathf.Tan(0.424115f);
			bridgeCamLocalPos += vector2 * (Mathf.Min(1f, b) * (1f - num));
		}
		float num2 = 1f - num;
		Vector3 localPosition = num2 * num2 * bridgeCamLocalPos + 2f * num2 * num * vector + num * num * holoCamLocalPos;
		Quaternion localRotation = Quaternion.Slerp(_bridgeCamLocalRot, _holoCamLocalRot, num);
		float fieldOfView = Mathf.Lerp(_bridgeCamFov, _holoCamFov, num);
		StageCamera.transform.localPosition = localPosition;
		StageCamera.transform.localRotation = localRotation;
		StageCamera.fieldOfView = fieldOfView;
	}

	private void EnsureWardrobeTypes()
	{
		if (_daType != null)
		{
			return;
		}
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		foreach (Assembly assembly in assemblies)
		{
			if (_daType == null)
			{
				_daType = assembly.GetType("Gfl2.Destroyer.DestroyerAppearance", throwOnError: false);
			}
			if (_echelonSettingsType == null)
			{
				_echelonSettingsType = assembly.GetType("Gfl2.Destroyer.EchelonSettings", throwOnError: false);
			}
			if (_facialEngineType == null)
			{
				_facialEngineType = assembly.GetType("Gfl2.Destroyer.FacialExpressionEngine", throwOnError: false);
			}
			if (_daType != null && _echelonSettingsType != null && _facialEngineType != null)
			{
				break;
			}
		}
	}

	public List<CharacterOptionItem> GetAvailableAdjutantOptions()
	{
		List<CharacterOptionItem> list = new List<CharacterOptionItem>();
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		try
		{
			EnsureWardrobeTypes();
			object obj = _daType?.GetField("Instance", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
			object obj2 = ((obj == null) ? null : _daType.GetField("catalog", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj));
			if (!(obj2?.GetType().GetProperty("PlayableCharacters", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj2) is IEnumerable enumerable))
			{
				return list;
			}
			foreach (object item in enumerable)
			{
				if (!IsBridgeDoll(item))
				{
					continue;
				}
				Type type = item.GetType();
				string text = type.GetField("id", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(item) as string;
				if (hashSet.Add(text))
				{
					string text2 = (type.GetField("name", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(item) as string) ?? text;
					string text3 = RememberedLook(obj2, text) ?? FirstLook(item, text);
					if (text3 != null)
					{
						list.Add(new CharacterOptionItem
						{
							RoleId = text,
							ChoiceId = text3,
							CardId = text3.Substring(0, text3.LastIndexOf('.')),
							CharacterName = text2,
							DisplayLabel = text2
						});
					}
				}
			}
		}
		catch (Exception ex)
		{
			_log?.LogWarning("[Bridge] Adjutant roster unavailable: " + ex.Message);
		}
		return list;
	}

	public string GetActiveEscortSummary(out int activeCount)
	{
		activeCount = 0;
		List<string> list = new List<string>(4);
		try
		{
			string[] charNames;
			string[] array = ResolveActiveEscortChoiceIds(out charNames);
			for (int i = 0; i < 4; i++)
			{
				if (!string.IsNullOrEmpty(array[i]))
				{
					activeCount++;
					if (!string.IsNullOrEmpty(charNames[i]))
					{
						list.Add(charNames[i]);
					}
				}
			}
		}
		catch
		{
		}
		if (activeCount == 0)
		{
			return ExiliumLanguage.Display("暂无随行护航 (单人孤狼)");
		}
		return string.Format(ExiliumLanguage.Display("护航 {0}/4: "), activeCount) + string.Join(" · ", list.Take(3)) + ((list.Count > 3) ? "…" : "");
	}

	public void ForceRefreshDolls()
	{
		_nextActorSyncTime = 0f;
		SyncBridgeDollsWithWardrobe();
	}

	private void SyncBridgeDollsWithWardrobe()
	{
		if (FaceBusy)
		{
			return;
		}
		try
		{
			EnsureWardrobeTypes();
			object obj = _daType?.GetField("Instance", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
			object obj2 = ((obj == null) ? null : _daType.GetField("catalog", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj));
			if (obj == null || obj2 == null)
			{
				return;
			}
			string text = ResolveRole(obj2, _previewRole ?? Plugin.CfgAdjutantChoiceId?.Value ?? "gfl2.groza.cn29186.base.default");
			if (_adjutantActor == null || _adjutantActor.ChoiceId != text)
			{
				if (_portraitOwner == this)
				{
					_litSubject = null;
				}
				_adjutantActor?.DestroyActor();
				Vector3 localPos = ToVec3(Manifest.adjutantPoint?.pos, new Vector3(-3.86f, 0.66f, 0.3f));
				Quaternion localRot = ToQuat(Manifest.adjutantPoint?.rot, new Quaternion(0f, -0.69466f, 0f, 0.71934f));
				_activeAdjutantDisplayName = "—";
				_adjutantActor = TrySpawnBridgeDoll(obj2, text, "BridgeAdjutant", localPos, localRot, out var characterShortName);
				if (!string.IsNullOrEmpty(characterShortName))
				{
					_activeAdjutantDisplayName = characterShortName;
				}
			}
			string[] charNames;
			string[] array = SeatPlan(obj2, ResolveActiveEscortChoiceIds(out charNames), _adjutantActor?.ChoiceId);
			for (int i = 0; i < 4; i++)
			{
				string text2 = array[i];
				if (string.IsNullOrEmpty(text2))
				{
					if (_escortActors[i] != null)
					{
						_escortActors[i].DestroyActor();
						_escortActors[i] = null;
					}
					continue;
				}
				int anchor = i;
				if (_escortActors[i] == null || _escortActors[i].ChoiceId != text2 || _escortActors[i].Anchor != anchor)
				{
					_escortActors[i]?.DestroyActor();
					BridgeEscortSlotDef obj3 = Manifest.escortPoints?.FirstOrDefault((BridgeEscortSlotDef p) => p != null && p.slot == anchor);
					Vector3 vector = ToVec3(obj3?.pos, ChartSeats[anchor]);
					Vector3 forward = Vector3.ProjectOnPlane(ToVec3(obj3?.lookAt, _holoTableLocalCenter) - vector, Vector3.up);
					Quaternion localRot2 = ((forward.sqrMagnitude > 0.0001f) ? Quaternion.LookRotation(forward, Vector3.up) : Quaternion.identity);
					_escortActors[i] = TryBindMember(obj2, text2, "BridgeEscort_" + (i + 1), vector, localRot2, anchor, out var _);
				}
			}
		}
		catch (Exception ex)
		{
			_log?.LogDebug("[ElmoMainMenu] Doll sync note: " + ex.Message);
		}
	}

	private string[] ResolveActiveEscortChoiceIds(out string[] charNames)
	{
		string[] array = new string[4];
		charNames = new string[4];
		try
		{
			EnsureWardrobeTypes();
			object obj = _daType?.GetField("Instance", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
			if (obj == null)
			{
				return array;
			}
			object obj2 = _daType.GetField("catalog", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj);
			// Use the same enabled slots and profile choices as the wardrobe preview.
			var readSeats = _daType.GetMethod("GetRequestedEscortIds", AllFlags, null, Type.EmptyTypes, null);
			if (readSeats != null)
			{
				if (!(readSeats.Invoke(obj, null) is string[] requested) || requested.Length != array.Length) return array;
				for (int slot = 0; slot < array.Length; slot++)
				{
					array[slot] = DollChoice(obj2, requested[slot], out var actorData);
					if (!string.IsNullOrEmpty(array[slot]))
					{
						charNames[slot] = actorData?.GetType().GetField("name", AllFlags)?.GetValue(actorData) as string ?? array[slot];
					}
				}
				return array;
			}
			// Older wardrobe builds expose only the individual settings and assignments.
			object obj3 = _daType.GetProperty("Assignments", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj) ?? _daType.GetField("assignments", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj);
			bool flag = true;
			MethodInfo methodInfo = null;
			if (_echelonSettingsType != null)
			{
				object obj4 = _echelonSettingsType.GetProperty("Current", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
				if (obj4 != null && obj4.GetType().GetField("MasterEnabled", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj4) is bool flag2)
				{
					flag = flag2;
				}
				methodInfo = _echelonSettingsType.GetMethod("GetSlot", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			}
			if (!flag)
			{
				return array;
			}
			if (obj2 == null || obj3 == null)
			{
				return array;
			}
			MethodInfo method = obj3.GetType().GetMethod("GetEffectiveForTarget", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[1] { typeof(string) }, null);
			IDictionary dictionary = ((method == null) ? (obj3.GetType().GetField("rules", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj3) as IDictionary) : null);
			for (int i = 0; i < 4; i++)
			{
				bool flag3 = true;
				if (methodInfo != null)
				{
					object obj5 = methodInfo.Invoke(null, new object[1] { i + 1 });
					if (obj5 != null && obj5.GetType().GetField("DeployEnabled", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj5) is bool flag4)
					{
						flag3 = flag4;
					}
				}
				if (flag3)
				{
					string text = "escort." + (i + 1);
					string raw = ((method == null) ? (dictionary?[text] as string) : (method.Invoke(obj3, new object[1] { text }) as string));
					object character;
					string text2 = DollChoice(obj2, raw, out character);
					if (text2 != null)
					{
						array[i] = text2;
						charNames[i] = (character.GetType().GetField("name", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(character) as string) ?? text2;
					}
				}
			}
		}
		catch (Exception ex)
		{
			_log?.LogDebug("[Bridge] Roster refresh: " + ex.GetBaseException().Message);
		}
		return array;
	}

	private SpawnedDollActor TrySpawnBridgeDoll(object catalog, string choiceId, string actorName, Vector3 localPos, Quaternion localRot, out string characterShortName)
	{
		return TryBindMember(catalog, choiceId, actorName, localPos, localRot, -1, out characterShortName);
	}

	private SpawnedDollActor TryBindMember(object catalog, string choiceId, string actorName, Vector3 localPos, Quaternion localRot, int seat, out string characterShortName)
	{
		characterShortName = null;
		GameObject gameObject = null;
		SpawnedDollActor spawnedDollActor = null;
		if (string.IsNullOrEmpty(choiceId) || catalog == null || DollChoice(catalog, choiceId, out var _) == null)
		{
			return null;
		}
		try
		{
			EnsureWardrobeTypes();
			Type type = catalog.GetType();
			if (type.GetField("choices", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(catalog) is IDictionary dictionary && dictionary.Contains(choiceId))
			{
				object obj = dictionary[choiceId];
				object obj2 = obj?.GetType().GetField("Character", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj);
				characterShortName = obj2?.GetType().GetField("name", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj2) as string;
			}
			object obj3 = type.GetMethod("Get", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[1] { typeof(string) }, null)?.Invoke(catalog, new object[1] { choiceId });
			if (obj3 == null)
			{
				return null;
			}
			Type type2 = obj3.GetType();
			MethodInfo methodInfo = type2.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault((MethodInfo m) => m.Name == "Bind" && m.GetParameters().Length == 3);
			MethodInfo methodInfo2 = type2.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault((MethodInfo m) => m.Name == "Materials" && m.GetParameters().Length == 1);
			MethodInfo methodInfo3 = type2.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault((MethodInfo m) => m.Name == "ResolveSlotMesh");
			type2.GetMethod("EnsureMeshReady", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.Invoke(obj3, null);
			type2.GetMethod("EnsureMaterialsReady", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.Invoke(obj3, null);
			methodInfo2?.Invoke(obj3, new object[1] { 0 });
			gameObject = new GameObject(actorName);
			gameObject.layer = 28;
			gameObject.transform.SetParent(StageRoot.transform, worldPositionStays: false);
			gameObject.transform.localPosition = localPos;
			gameObject.transform.localRotation = localRot;
			float num = ((actorName == "BridgeAdjutant") ? 0.955f : 0.875f);
			gameObject.transform.localScale = Vector3.one * num;
			Dictionary<string, Transform> dictionary2 = BuildParentedRestSkeletonLookup(obj3, type2, gameObject.transform);
			MethodInfo methodInfo4 = type2.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault((MethodInfo m) => m.Name == "CreateOriginalRig");
			if (methodInfo4 == null)
			{
				UnityEngine.Object.Destroy(gameObject);
				return null;
			}
			int instanceID = gameObject.GetInstanceID();
			ParameterInfo[] parameters = methodInfo4.GetParameters();
			object[] array = new object[parameters.Length];
			array[0] = dictionary2;
			if (parameters.Length > 1)
			{
				array[1] = true;
			}
			if (parameters.Length > 2)
			{
				array[2] = null;
			}
			if (parameters.Length > 3)
			{
				array[3] = instanceID;
			}
			for (int num2 = 4; num2 < parameters.Length; num2++)
			{
				array[num2] = (parameters[num2].HasDefaultValue ? parameters[num2].DefaultValue : null);
			}
			object obj4 = methodInfo4.Invoke(obj3, array);
			if (obj4 == null)
			{
				UnityEngine.Object.Destroy(gameObject);
				return null;
			}
			Type type3 = obj4.GetType();
			ApplyNaturalStandingDriverPosture(gameObject.transform, dictionary2);
			object obj5 = type2.GetProperty("Motion", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj3) ?? type2.GetField("Motion", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj3);
			spawnedDollActor = new SpawnedDollActor
			{
				Anchor = seat,
				Catalog = catalog,
				Variant = ((_variantOwner != null && _variantOwner.GetValue(obj3) != obj3) ? obj3 : null),
				ChoiceId = choiceId,
				Root = gameObject,
				OwnerBodyId = instanceID,
				RigInstance = obj4,
				WardrobePack = obj3,
				PoseMethod = type3.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault((MethodInfo m) => m.Name == "Pose" && m.GetParameters().Length == 8),
				AnimTimeProp = type3.GetProperty("AnimationTime", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic),
				MotionInstance = obj5,
				ApplyFacialEngineMethod = _facialEngineType?.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault((MethodInfo m) => m.Name == "ApplyToRenderer" && m.GetParameters().Length == 12),
				FallbackApplyExprMethod = obj5?.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault((MethodInfo m) => m.Name == "ApplyExpressions" && m.GetParameters().Length == 5)
			};
			Transform[] array2 = (type3.GetProperty("ProxyBones", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj4) as Transform[]) ?? (type3.GetField("proxy", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj4) as Transform[]);
			Dictionary<string, int> dictionary3 = (type3.GetProperty("BoneIds", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj4) as Dictionary<string, int>) ?? (type3.GetField("ids", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj4) as Dictionary<string, int>);
			if (actorName == "BridgeAdjutant" || spawnedDollActor.AtTable)
			{
				spawnedDollActor.Joints = array2;
				spawnedDollActor.JointIndex = dictionary3;
				spawnedDollActor.Sight = BindAdjutantGaze(gameObject.transform, array2, dictionary3);
				BindLook(spawnedDollActor);
				spawnedDollActor.Stance = BindStandingPose(spawnedDollActor, array2, dictionary3);
			}
			object obj6 = type2.GetProperty("OriginalLibrary", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj3) ?? type2.GetField("originalLibrary", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj3);
			object obj7 = ((obj6 == null) ? null : (obj6.GetType().GetProperty("Layer", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj6) ?? obj6.GetType().GetField("layer", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj6)));
			MethodInfo methodInfo5 = obj7?.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault((MethodInfo m) => m.Name == "Register");
			for (int num3 = 0; num3 < 3; num3++)
			{
				object obj8 = methodInfo?.Invoke(obj3, new object[3] { num3, dictionary2, obj4 });
				Material[] array3 = methodInfo2?.Invoke(obj3, new object[1] { num3 }) as Material[];
				if (obj8 == null || array3 == null)
				{
					continue;
				}
				Type type4 = obj8.GetType();
				Transform[] array4 = (type4.GetField("Bones", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj8) as Transform[]) ?? (type4.GetProperty("Bones", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj8) as Transform[]);
				Mesh mesh = methodInfo3?.Invoke(obj3, new object[2] { num3, false }) as Mesh;
				if (array4 == null || mesh == null)
				{
					continue;
				}
				GameObject obj9 = new GameObject($"DollSlot_{num3}");
				obj9.layer = 28;
				obj9.transform.SetParent(gameObject.transform, worldPositionStays: false);
				SkinnedMeshRenderer skinnedMeshRenderer = obj9.AddComponent<SkinnedMeshRenderer>();
				spawnedDollActor.Slots[num3] = skinnedMeshRenderer;
				if (array2 != null && dictionary3 != null && dictionary3.TryGetValue("Root_M", out var value) && value >= 0 && value < array2.Length)
				{
					skinnedMeshRenderer.rootBone = array2[value];
				}
				skinnedMeshRenderer.sharedMesh = mesh;
				skinnedMeshRenderer.bones = array4;
				skinnedMeshRenderer.sharedMaterials = array3;
				skinnedMeshRenderer.quality = SkinQuality.Bone4;
				skinnedMeshRenderer.updateWhenOffscreen = true;
				skinnedMeshRenderer.skinnedMotionVectors = false;
				skinnedMeshRenderer.lightProbeUsage = LightProbeUsage.Off;
				skinnedMeshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
				skinnedMeshRenderer.shadowCastingMode = ShadowCastingMode.Off;
				skinnedMeshRenderer.receiveShadows = false;
				skinnedMeshRenderer.localBounds = new Bounds(Vector3.zero, new Vector3(4.5f, 4.5f, 4.5f));
				if (num3 == 2 && spawnedDollActor.Sight != null)
				{
					BindIrisSurfaces(spawnedDollActor.Sight, mesh, array4, !spawnedDollActor.AtTable);
				}
				if (num3 == 2 && mesh.blendShapeCount > 0)
				{
					spawnedDollActor.HeadRenderer = skinnedMeshRenderer;
					spawnedDollActor.FaceWeights = new float[mesh.blendShapeCount];
				}
				if (obj7 != null && methodInfo5 != null)
				{
					ParameterInfo[] parameters2 = methodInfo5.GetParameters();
					object[] array5 = new object[parameters2.Length];
					array5[0] = skinnedMeshRenderer;
					array5[1] = obj4;
					array5[2] = num3;
					if (parameters2.Length > 3)
					{
						array5[3] = true;
					}
					if (parameters2.Length > 4)
					{
						array5[4] = null;
					}
					if (parameters2.Length > 5)
					{
						array5[5] = gameObject.transform;
					}
					if (parameters2.Length > 6)
					{
						array5[6] = false;
					}
					if (parameters2.Length > 7)
					{
						array5[7] = "elmo_bridge_" + actorName;
					}
					methodInfo5.Invoke(obj7, array5);
					spawnedDollActor.RegisteredLayers.Add(Tuple.Create(obj7, skinnedMeshRenderer));
				}
			}
			SetLayerRecursively(gameObject.transform, 28);
			for (int num4 = 0; num4 < 20; num4++)
			{
				spawnedDollActor.StepPose();
			}
			if (actorName == "BridgeAdjutant" || spawnedDollActor.AtTable)
			{
				try
				{
					spawnedDollActor.Resident = ResidentIdle.Load(this, Path.Combine(_assetsDir, "bridge_idle.bin"), spawnedDollActor, array2, dictionary3);
					if (ResidentMotionEnabled && NaturalStandingEnabled && spawnedDollActor.Resident != null)
					{
						spawnedDollActor.SetResidentSkin(enabled: true);
						spawnedDollActor.Resident.Apply(spawnedDollActor, 0f);
						if (spawnedDollActor.AtTable)
						{
							spawnedDollActor.Post = CreatePost(spawnedDollActor);
							spawnedDollActor.Resident.BindLong(spawnedDollActor, array2, dictionary3);
						}
					}
				}
				catch (Exception ex)
				{
					_log?.LogWarning("[Bridge] Resident pose unavailable for " + choiceId + ": " + ex.Message);
					if (!spawnedDollActor.AtTable)
					{
						spawnedDollActor.SetResidentSkin(enabled: false);
						spawnedDollActor.Resident = null;
					}
				}
			}
			return spawnedDollActor;
		}
		catch (Exception ex2)
		{
			if (spawnedDollActor != null)
			{
				spawnedDollActor.DestroyActor();
			}
			else if ((bool)gameObject)
			{
				UnityEngine.Object.Destroy(gameObject);
			}
			_log?.LogWarning("[ElmoMainMenu] Failed spawning bridge doll '" + choiceId + "': " + ex2.Message);
			return null;
		}
	}

	private static Dictionary<string, Transform> BuildParentedRestSkeletonLookup(object pack, Type packType, Transform actorRoot)
	{
		Dictionary<string, Transform> dictionary = new Dictionary<string, Transform>(StringComparer.Ordinal);
		int n;
		Transform[] trs;
		int[] parentIndices;
		Vector3[] restPosInActor;
		Quaternion[] restRotInActor;
		bool[] placed;
		if (packType.GetField("rig", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(pack) is Array { Length: >0 } array)
		{
			n = array.Length;
			Type type = array.GetValue(0).GetType();
			FieldInfo field = type.GetField("Name", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			FieldInfo field2 = type.GetField("Bind", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			FieldInfo field3 = type.GetField("Parent", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			trs = new Transform[n];
			parentIndices = new int[n];
			restPosInActor = new Vector3[n];
			restRotInActor = new Quaternion[n];
			for (int i = 0; i < n; i++)
			{
				parentIndices[i] = -1;
				object value = array.GetValue(i);
				if (value == null)
				{
					continue;
				}
				string text = field?.GetValue(value) as string;
				if (!string.IsNullOrEmpty(text))
				{
					Matrix4x4 matrix4x = Matrix4x4.identity;
					if (field2?.GetValue(value) is Matrix4x4 matrix4x2)
					{
						matrix4x = matrix4x2.inverse;
					}
					if (field3?.GetValue(value) is int num)
					{
						parentIndices[i] = num;
					}
					restPosInActor[i] = new Vector3(matrix4x.m03, matrix4x.m13, matrix4x.m23);
					restRotInActor[i] = matrix4x.rotation;
					GameObject gameObject = new GameObject(text);
					gameObject.layer = 28;
					gameObject.transform.SetParent(actorRoot, worldPositionStays: false);
					trs[i] = gameObject.transform;
					if (!dictionary.ContainsKey(text))
					{
						dictionary[text] = gameObject.transform;
					}
				}
			}
			for (int j = 0; j < n; j++)
			{
				Transform transform = trs[j];
				if (!(transform == null))
				{
					bool num2 = string.Equals(transform.name, "Base HumanPelvis", StringComparison.Ordinal);
					int num3 = parentIndices[j];
					if (!num2 && num3 >= 0 && num3 < n && trs[num3] != null)
					{
						transform.SetParent(trs[num3], worldPositionStays: false);
					}
					else
					{
						transform.SetParent(actorRoot, worldPositionStays: false);
					}
				}
			}
			placed = new bool[n];
			for (int k = 0; k < n; k++)
			{
				PlaceRecursive(k);
			}
		}
		if (!dictionary.ContainsKey("Base HumanPelvis"))
		{
			GameObject gameObject2 = new GameObject("Base HumanPelvis");
			gameObject2.layer = 28;
			gameObject2.transform.SetParent(actorRoot, worldPositionStays: false);
			gameObject2.transform.localPosition = new Vector3(0f, 0.9f, 0f);
			gameObject2.transform.localRotation = Quaternion.Euler(-90f, -90f, 0f);
			dictionary["Base HumanPelvis"] = gameObject2.transform;
		}
		return dictionary;
		void PlaceRecursive(int idx)
		{
			if (idx >= 0 && idx < n && !placed[idx])
			{
				int num4 = parentIndices[idx];
				if (num4 >= 0 && num4 < n && num4 != idx && !placed[num4])
				{
					PlaceRecursive(num4);
				}
				placed[idx] = true;
				Transform transform2 = trs[idx];
				if (!(transform2 == null))
				{
					transform2.position = actorRoot.TransformPoint(restPosInActor[idx]);
					transform2.rotation = actorRoot.rotation * restRotInActor[idx];
					transform2.localScale = Vector3.one;
				}
			}
		}
	}

	private static void ApplyNaturalStandingDriverPosture(Transform actorRoot, Dictionary<string, Transform> lookup)
	{
		if (!(actorRoot == null) && lookup != null)
		{
			LowerDriverArmFromTPose(actorRoot, lookup, "Base HumanLUpperarm", "Base HumanLPalm");
			LowerDriverArmFromTPose(actorRoot, lookup, "Base HumanRUpperarm", "Base HumanRPalm");
			AdductDriverLegStance(actorRoot, lookup, "Base HumanLThigh1", "Base HumanLFoot");
			AdductDriverLegStance(actorRoot, lookup, "Base HumanRThigh1", "Base HumanRFoot");
		}
	}

	private static void LowerDriverArmFromTPose(Transform actorRoot, Dictionary<string, Transform> lookup, string upperName, string palmName)
	{
		if (lookup.TryGetValue(upperName, out var value) && lookup.TryGetValue(palmName, out var value2) && !(value == null) && !(value2 == null))
		{
			Vector3 vector = value2.position - value.position;
			if (!(vector.sqrMagnitude < 0.0001f))
			{
				Vector3 normalized = vector.normalized;
				Vector3 normalized2 = (normalized * 0.24f - actorRoot.up * 0.97f + actorRoot.forward * 0.05f).normalized;
				value.rotation = Quaternion.FromToRotation(normalized, normalized2) * value.rotation;
			}
		}
	}

	private static void AdductDriverLegStance(Transform actorRoot, Dictionary<string, Transform> lookup, string thighName, string footName)
	{
		if (!lookup.TryGetValue(thighName, out var value) || !lookup.TryGetValue(footName, out var value2) || value == null || value2 == null)
		{
			return;
		}
		Vector3 vector = actorRoot.InverseTransformPoint(value.position);
		Vector3 vector2 = actorRoot.InverseTransformPoint(value2.position);
		if (!(Mathf.Abs(vector2.x) <= 0.088f))
		{
			Vector3 vector3 = vector2 - vector;
			float magnitude = vector3.magnitude;
			if (!(magnitude < 0.2f))
			{
				float num = Mathf.Sign(vector2.x) * 0.086f - vector.x;
				float num2 = vector2.z - vector.z;
				float y = 0f - Mathf.Sqrt(Mathf.Max(0.04f, magnitude * magnitude - num * num - num2 * num2));
				Vector3 vector4 = new Vector3(num, y, num2);
				Vector3 fromDirection = actorRoot.TransformDirection(vector3.normalized);
				Vector3 toDirection = actorRoot.TransformDirection(vector4.normalized);
				value.rotation = Quaternion.FromToRotation(fromDirection, toDirection) * value.rotation;
			}
		}
	}

	private void FinalizeStaticBridgeMeshes()
	{
		List<Mesh> finalizeStaticMeshes = _finalizeStaticMeshes;
		_finalizeStaticMeshes = null;
		if (finalizeStaticMeshes == null || finalizeStaticMeshes.Count == 0 || StageRoot == null)
		{
			return;
		}
		HashSet<Mesh> referenced = new HashSet<Mesh>();
		HashSet<Mesh> keepReadable = new HashSet<Mesh>();
		MeshFilter[] componentsInChildren = StageRoot.GetComponentsInChildren<MeshFilter>(includeInactive: true);
		foreach (MeshFilter meshFilter in componentsInChildren)
		{
			if (meshFilter != null && meshFilter.sharedMesh != null)
			{
				referenced.Add(meshFilter.sharedMesh);
			}
		}
		SkinnedMeshRenderer[] componentsInChildren2 = StageRoot.GetComponentsInChildren<SkinnedMeshRenderer>(includeInactive: true);
		foreach (SkinnedMeshRenderer skinnedMeshRenderer in componentsInChildren2)
		{
			if (skinnedMeshRenderer != null && skinnedMeshRenderer.sharedMesh != null)
			{
				referenced.Add(skinnedMeshRenderer.sharedMesh);
			}
		}
		MeshCollider[] componentsInChildren3 = StageRoot.GetComponentsInChildren<MeshCollider>(includeInactive: true);
		foreach (MeshCollider meshCollider in componentsInChildren3)
		{
			if (meshCollider != null)
			{
				KeepReadable(meshCollider.sharedMesh);
			}
		}
		ParticleSystem[] componentsInChildren4 = StageRoot.GetComponentsInChildren<ParticleSystem>(includeInactive: true);
		foreach (ParticleSystem particleSystem in componentsInChildren4)
		{
			if (particleSystem == null)
			{
				continue;
			}
			ParticleSystem.ShapeModule shape = particleSystem.shape;
			KeepReadable(shape.mesh);
			MeshRenderer meshRenderer = shape.meshRenderer;
			if (meshRenderer != null)
			{
				MeshFilter component = meshRenderer.GetComponent<MeshFilter>();
				if (component != null)
				{
					KeepReadable(component.sharedMesh);
				}
			}
			SkinnedMeshRenderer skinnedMeshRenderer2 = shape.skinnedMeshRenderer;
			if (skinnedMeshRenderer2 != null)
			{
				KeepReadable(skinnedMeshRenderer2.sharedMesh);
			}
		}
		ParticleSystemRenderer[] componentsInChildren5 = StageRoot.GetComponentsInChildren<ParticleSystemRenderer>(includeInactive: true);
		foreach (ParticleSystemRenderer particleSystemRenderer in componentsInChildren5)
		{
			if (particleSystemRenderer == null)
			{
				continue;
			}
			KeepReadable(particleSystemRenderer.mesh);
			int meshCount = particleSystemRenderer.meshCount;
			if (meshCount > 0)
			{
				Mesh[] array = new Mesh[meshCount];
				int meshes = particleSystemRenderer.GetMeshes(array);
				for (int j = 0; j < meshes; j++)
				{
					KeepReadable(array[j]);
				}
			}
		}
		HashSet<Mesh> hashSet = new HashSet<Mesh>();
		int num = 0;
		int num2 = 0;
		for (int k = 0; k < finalizeStaticMeshes.Count; k++)
		{
			Mesh mesh = finalizeStaticMeshes[k];
			if (!(mesh == null) && hashSet.Add(mesh) && !(mesh == _antPose) && !(mesh == _antRim))
			{
				if (!referenced.Contains(mesh))
				{
					_meshes.Remove(mesh);
					UnityEngine.Object.Destroy(mesh);
					num++;
				}
				else if (mesh.isReadable && !keepReadable.Contains(mesh))
				{
					mesh.UploadMeshData(markNoLongerReadable: true);
					num2++;
				}
			}
		}
		if (num > 0 || num2 > 0)
		{
			_log?.LogInfo($"[ElmoMainMenu] Finalized static bridge meshes: uploadedNonReadable={num2}, destroyedOrphans={num}.");
		}
		void KeepReadable(Mesh m)
		{
			if (!(m == null))
			{
				referenced.Add(m);
				keepReadable.Add(m);
			}
		}
	}

	private static void SetLayerRecursively(Transform root, int layer)
	{
		if (root == null)
		{
			return;
		}
		root.gameObject.layer = layer;
		foreach (Transform item in root)
		{
			SetLayerRecursively(item, layer);
		}
	}

	private static Vector3 ToVec3(float[] a, Vector3 def)
	{
		if (a == null || a.Length < 3)
		{
			return def;
		}
		return new Vector3(a[0], a[1], a[2]);
	}

	private static Quaternion ToQuat(float[] a, Quaternion def)
	{
		if (a == null || a.Length < 4)
		{
			return def;
		}
		return new Quaternion(a[0], a[1], a[2], a[3]);
	}

	private static string ReadStr(BinaryReader br)
	{
		ushort num = br.ReadUInt16();
		if (num != 0)
		{
			return Encoding.UTF8.GetString(br.ReadBytes(num));
		}
		return "";
	}

	private static Vector3 ReadVec3(BinaryReader br)
	{
		return new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
	}

	private static Vector4 ReadVec4(BinaryReader br)
	{
		return new Vector4(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
	}

	private static Vector2[] ReadVec2Array(BinaryReader br, uint count)
	{
		return SceneArrayReader.Read<Vector2>(br, count, 8);
	}

	private static Vector3[] ReadVec3Array(BinaryReader br, uint count)
	{
		return SceneArrayReader.Read<Vector3>(br, count, 12);
	}

	private static Vector4[] ReadVec4Array(BinaryReader br, uint count)
	{
		return SceneArrayReader.Read<Vector4>(br, count, 16);
	}

	private static Color[] ReadColorArray(BinaryReader br, uint count)
	{
		return SceneArrayReader.Read<Color>(br, count, 16);
	}

	private static int[] ReadIntArrayFromUInt32(BinaryReader br, uint count)
	{
		return SceneArrayReader.Read<int>(br, count, 4);
	}

	private void OnDestroy()
	{
		DropFace();
		StopBridgeParticles();
		_vfxParticles.Clear();
		if (_localCardQuad)
		{
			UnityEngine.Object.Destroy(_localCardQuad);
			_localCardQuad = null;
		}
		if ((bool)StageCamera)
		{
			StageCamera.enabled = false;
		}
		ReleaseHiddenPortrait();
		if (_portraitOwner == this)
		{
			_portraitOwner = null;
			_litSubject = null;
		}
		ReleaseContact();
		ReleaseProjectionShadow();
		_tableAir?.Dispose();
		_tableAir = null;
		_adjutantActor?.DestroyActor();
		for (int i = 0; i < _escortActors.Length; i++)
		{
			_escortActors[i]?.DestroyActor();
		}
		if (StageCamera != null)
		{
			if (_afterEverythingCmd != null)
			{
				StageCamera.RemoveCommandBuffer(CameraEvent.AfterEverything, _afterEverythingCmd);
			}
			StageCamera.targetTexture = null;
		}
		if (_afterEverythingCmd != null)
		{
			_afterEverythingCmd.Release();
			_afterEverythingCmd = null;
		}
		if (_alphaSealQuadMesh != null)
		{
			UnityEngine.Object.Destroy(_alphaSealQuadMesh);
			_alphaSealQuadMesh = null;
		}
		ReleaseBloomPyramidResources();
		if (_bridgeAaMaterial != null)
		{
			UnityEngine.Object.Destroy(_bridgeAaMaterial);
			_bridgeAaMaterial = null;
		}
		if (_bridgeAaTriangle != null)
		{
			UnityEngine.Object.Destroy(_bridgeAaTriangle);
			_bridgeAaTriangle = null;
		}
		_bridgeAaProps = null;
		_bridgeAaShader = null;
		_bridgeAaShaderProbed = false;
		if (_bridgeProbeCubemap != null)
		{
			_bridgeProbeCubemap.Release();
			UnityEngine.Object.Destroy(_bridgeProbeCubemap);
			_bridgeProbeCubemap = null;
		}
		if (StageRenderTexture != null)
		{
			StageRenderTexture.Release();
			UnityEngine.Object.Destroy(StageRenderTexture);
		}
		if (StageDisplayTexture != null)
		{
			StageDisplayTexture.Release();
			UnityEngine.Object.Destroy(StageDisplayTexture);
		}
		if (_alphaSealMat != null)
		{
			UnityEngine.Object.Destroy(_alphaSealMat);
		}
		foreach (Material material in _materials)
		{
			if (material != null)
			{
				UnityEngine.Object.Destroy(material);
			}
		}
		foreach (Mesh mesh in _meshes)
		{
			if (mesh != null)
			{
				UnityEngine.Object.Destroy(mesh);
			}
		}
		_finalizeStaticMeshes = null;
		foreach (KeyValuePair<string, Texture2D> texture in _textures)
		{
			if (texture.Value != null)
			{
				UnityEngine.Object.Destroy(texture.Value);
			}
		}
		foreach (KeyValuePair<string, Cubemap> cubemap in _cubemaps)
		{
			if (cubemap.Value != null)
			{
				UnityEngine.Object.Destroy(cubemap.Value);
			}
		}
		_cubemaps.Clear();
		_bridgeProbes.Clear();
		if (_softParticleTex != null)
		{
			UnityEngine.Object.Destroy(_softParticleTex);
		}
		if (_whiteTex != null)
		{
			UnityEngine.Object.Destroy(_whiteTex);
		}
		if (_flatBumpTex != null)
		{
			UnityEngine.Object.Destroy(_flatBumpTex);
		}
		if (_midGreyTex != null)
		{
			UnityEngine.Object.Destroy(_midGreyTex);
		}
		if (_ownsShaderBundle && _shaderBundle != null)
		{
			_shaderBundle.Unload(unloadAllLoadedObjects: true);
		}
		if (StageRoot != null)
		{
			UnityEngine.Object.Destroy(StageRoot);
		}
	}

	internal static float EaseSelection(float x)
	{
		x = Mathf.Clamp01(x);
		return x * x * x * (10f + x * (6f * x - 15f));
	}

	internal void RequestSelection(bool wanted)
	{
		if (wanted != _selectionWanted)
		{
			_selectionWanted = wanted;
			SelectionWait = ((wanted && !_quietDrive && _optic != null) ? _optic.RemainingMove() : 0f);
		}
	}

	internal void ResetSelection()
	{
		_selectionWanted = (_quietDrive = false);
		float num = (SelectionWait = 0f);
		float handoffSweep = (SelectionPhase = num);
		_selectionVelocity = (_handoffSweep = handoffSweep);
	}

	private void StepSelection(float dt)
	{
		if (!_quietDrive)
		{
			if (!_selectionWanted)
			{
				return;
			}
			if (SelectionWait > 0f)
			{
				SelectionWait = Mathf.Max(0f, SelectionWait - dt);
				return;
			}
			_handoffSweep = _optic.Sweep;
			_quietDrive = true;
		}
		_optic.ContinueIdle();
		bool flag = _selectionWanted || _handoffSweep > 0.0001f;
		_selectionVelocity = Mathf.MoveTowards(_selectionVelocity, flag ? 2.68f : (-1.94f), dt * 18f);
		SelectionPhase = Mathf.Clamp01(SelectionPhase + dt * _selectionVelocity);
		if (SelectionPhase == 1f)
		{
			_handoffSweep = 0f;
			if (_selectionVelocity > 0f)
			{
				_selectionVelocity = 0f;
			}
		}
		if (SelectionPhase == 0f)
		{
			if (_selectionVelocity < 0f)
			{
				_selectionVelocity = 0f;
			}
			if (!flag)
			{
				_quietDrive = false;
			}
		}
	}

	private StandingPose BindStandingPose(SpawnedDollActor actor, Transform[] bones, Dictionary<string, int> ids)
	{
		if (bones == null || ids == null)
		{
			return null;
		}
		object motionInstance = actor.MotionInstance;
		string text = motionInstance?.GetType().GetProperty("SourceModel", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(motionInstance) as string;
		string value = null;
		if (!string.IsNullOrEmpty(text))
		{
			Manifest.standingProfiles?.TryGetValue(text, out value);
		}
		StandingPose standingPose = new StandingPose
		{
			Root = actor.Root.transform,
			Spine = Bone("Spine2_M"),
			Chest = Bone("Chest_M"),
			Pelvis = Bone("Root_M"),
			Style = (value ?? "relaxed")
		};
		if (standingPose.Spine == null || standingPose.Chest == null || standingPose.Pelvis == null)
		{
			return null;
		}
		for (int i = 0; i < 2; i++)
		{
			string text2 = ((i == 0) ? "_L" : "_R");
			StandingArm standingArm = new StandingArm
			{
				Left = (i == 0),
				Collar = Bone("Scapula" + text2),
				Shoulder = Bone("Shoulder" + text2),
				Index = Bone("IndexFinger1" + text2),
				Pinky = Bone("PinkyFinger1" + text2),
				Elbow = Bone("Elbow" + text2),
				Wrist = Bone("Wrist" + text2),
				Hip = Bone("Hip" + text2)
			};
			if (standingArm.Shoulder == null || standingArm.Elbow == null || standingArm.Wrist == null || standingArm.Hip == null || !standingArm.Elbow.IsChildOf(standingArm.Shoulder) || !standingArm.Wrist.IsChildOf(standingArm.Elbow))
			{
				return null;
			}
			if (standingArm.Collar != null && !standingArm.Shoulder.IsChildOf(standingArm.Collar))
			{
				standingArm.Collar = null;
			}
			standingPose.Arms[i] = standingArm;
		}
		_log?.LogInfo("[Bridge] Standing pose model=" + text + ", class=" + standingPose.Style);
		return standingPose;
		Transform Bone(string key)
		{
			if (!ids.TryGetValue(key, out var value2) || (uint)value2 >= bones.Length)
			{
				return null;
			}
			return bones[value2];
		}
	}

	private void RestoreStance()
	{
		StandingPose standingPose = _adjutantActor?.Stance;
		if (standingPose != null && standingPose.Applied)
		{
			if (standingPose.Spine != null)
			{
				standingPose.Spine.localRotation = standingPose.TorsoPose;
			}
			if (standingPose.Chest != null)
			{
				standingPose.Chest.localRotation = standingPose.ChestPose;
			}
			StandingArm[] arms = standingPose.Arms;
			for (int i = 0; i < arms.Length; i++)
			{
				arms[i].Restore();
			}
			standingPose.Applied = false;
		}
	}

	private static void SolveStandingArm(StandingPose p, StandingArm a, bool atHip, float breath)
	{
		Vector3 up = p.Root.up;
		Vector3 forward = p.Root.forward;
		float num = ((Vector3.Dot(a.Shoulder.position - p.Pelvis.position, p.Root.right) >= 0f) ? 1f : (-1f));
		Vector3 vector = p.Root.right * num;
		if (a.Collar != null)
		{
			Vector3 vector2 = a.Shoulder.position - a.Collar.position;
			if (vector2.sqrMagnitude > 0.0001f)
			{
				a.Collar.rotation = Quaternion.FromToRotation(vector2, vector2 - up * (vector2.magnitude * (atHip ? 0.046f : 0.093f))) * a.Collar.rotation;
			}
		}
		Vector3 position = a.Shoulder.position;
		Vector3 fromDirection = a.Elbow.position - position;
		Vector3 vector3 = a.Wrist.position - a.Elbow.position;
		float magnitude = fromDirection.magnitude;
		float magnitude2 = vector3.magnitude;
		float num2 = magnitude + magnitude2;
		if (magnitude < 0.05f || magnitude2 < 0.05f)
		{
			return;
		}
		float num3 = Vector3.Dot(position - p.Pelvis.position, vector);
		float num4 = Vector3.Dot(a.Hip.position - p.Pelvis.position, vector);
		float num5 = Mathf.Max(num3 + 0.04f * num2, num4 + num2 * 0.194f);
		Vector3 vector4;
		Vector3 vector5;
		if (p.Style == "front")
		{
			vector4 = p.Pelvis.position + vector * (num2 * 0.082f) + up * (num2 * (a.Left ? 0.074f : 0.018f)) + forward * (num2 * (a.Left ? 0.422f : 0.357f));
			vector5 = vector - forward * 0.22f;
		}
		else if (p.Style == "cross")
		{
			vector4 = p.Pelvis.position - vector * (num2 * 0.118f) + up * (num2 * (a.Left ? 0.444f : 0.329f)) + forward * (num2 * (a.Left ? 0.424f : 0.335f));
			vector5 = vector * 0.98f - up * 0.7f + forward * 0.35f;
		}
		else if (atHip)
		{
			vector4 = p.Pelvis.position + vector * num5 + up * (num2 * 0.108f) + forward * (num2 * 0.122f);
			vector5 = vector * 0.89f - forward * 0.49f;
		}
		else
		{
			float num6 = (a.Left ? 0.939f : 0.925f);
			float num7 = Mathf.Max(0.14f * num2 + num3, num4 + num2 * 0.281f);
			float num8 = Vector3.Dot(position - p.Pelvis.position, up) - num6 * num2;
			vector4 = p.Pelvis.position + up * num8 + vector * num7 + forward * (num2 * ((a.Left ? 0.068f : 0.102f) + 0.004f * breath));
			vector5 = vector * 0.136f - forward;
		}
		Vector3 normalized = (vector4 - position).normalized;
		float num9 = Mathf.Clamp(Vector3.Distance(vector4, position), Mathf.Abs(magnitude - magnitude2) + 0.001f, num2 * 0.99f);
		float num10 = (num9 * num9 + magnitude * magnitude - magnitude2 * magnitude2) / (2f * num9);
		float num11 = Mathf.Sqrt(Mathf.Max(0f, magnitude * magnitude - num10 * num10));
		Vector3 toDirection = normalized * num10 + Vector3.ProjectOnPlane(vector5, normalized).normalized * num11;
		Quaternion rotation = a.Wrist.rotation;
		a.Shoulder.rotation = Quaternion.FromToRotation(fromDirection, toDirection) * a.Shoulder.rotation;
		a.Elbow.rotation = Quaternion.FromToRotation(a.Wrist.position - a.Elbow.position, position + normalized * num9 - a.Elbow.position) * a.Elbow.rotation;
		float t = (atHip ? 0.68f : ((p.Style == "cross") ? 0.015f : ((p.Style == "front") ? 0.15f : 0.28f)));
		a.Wrist.rotation = Quaternion.Slerp(a.Wrist.rotation, rotation, t);
		if ((p.Style == "cross" || p.Style == "front") && a.Index != null && a.Pinky != null)
		{
			Vector3 fromDirection2 = (a.Index.position + a.Pinky.position) * 0.5f - a.Wrist.position;
			Vector3 toDirection2 = ((p.Style == "cross") ? (-vector - forward * (a.Left ? 0.48f : 0.55f) + up * (a.Left ? 0.32f : 0.16f)) : (-vector * 0.67f - up - forward * (a.Left ? 0.13f : 0.04f)));
			if (fromDirection2.sqrMagnitude > 1E-05f)
			{
				a.Wrist.rotation = Quaternion.FromToRotation(fromDirection2, toDirection2) * a.Wrist.rotation;
			}
		}
	}

	private void ApplyStandingPose()
	{
		StandingPose standingPose = _adjutantActor?.Stance;
		if (!NaturalStandingEnabled || standingPose == null || standingPose.Applied || standingPose.Root == null || !standingPose.Root.gameObject.activeInHierarchy)
		{
			return;
		}
		standingPose.TorsoPose = standingPose.Spine.localRotation;
		standingPose.ChestPose = standingPose.Chest.localRotation;
		StandingArm[] arms = standingPose.Arms;
		for (int i = 0; i < arms.Length; i++)
		{
			arms[i].Store();
		}
		standingPose.Applied = true;
		standingPose.Phase = Mathf.Repeat(standingPose.Phase + Mathf.Min(Time.unscaledDeltaTime, 0.06f) * MathF.PI, MathF.PI * 2f);
		float num = Mathf.Sin(standingPose.Phase);
		float num2 = ((!(standingPose.Style == "hipR")) ? 1 : (-1));
		Vector3 up = standingPose.Root.up;
		Vector3 forward = standingPose.Root.forward;
		standingPose.Spine.rotation = Quaternion.AngleAxis(num2 * (1.62f + 0.18f * num), forward) * standingPose.Spine.rotation;
		standingPose.Chest.rotation = Quaternion.AngleAxis((0f - num2) * 0.93f, forward) * standingPose.Chest.rotation;
		if (StageCamera != null && HoloFlightProgress < 0.28f)
		{
			Vector3 position = standingPose.Arms[0].Shoulder.position;
			Vector3 position2 = standingPose.Arms[1].Shoulder.position;
			Vector3 vector = Vector3.Cross(position2 - position, up);
			if (Vector3.Dot(vector, forward) < 0f)
			{
				vector = -vector;
			}
			Vector3 to = Vector3.ProjectOnPlane(StageRoot.transform.TransformPoint(_bridgeCamLocalPos) - (position + position2) * 0.5f, up);
			float num3 = Mathf.Clamp(Vector3.SignedAngle(vector, to, up), -10f, 10f);
			float num4 = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.015f, 0.28f, HoloFlightProgress));
			standingPose.Chest.rotation = Quaternion.AngleAxis(num4 * num3, up) * standingPose.Chest.rotation;
		}
		arms = standingPose.Arms;
		foreach (StandingArm standingArm in arms)
		{
			SolveStandingArm(standingPose, standingArm, standingPose.Style == "hips" || standingPose.Style == (standingArm.Left ? "hipL" : "hipR"), num);
		}
	}

	private static void FitNape(SkinnedMeshRenderer renderer, Transform[] palette, Transform head, Transform neck)
	{
		if (!head || !neck || !renderer || !renderer.sharedMesh)
		{
			return;
		}
		int num = Array.IndexOf(palette, head);
		int num2 = Array.IndexOf(palette, neck);
		if (num < 0 || num2 < 0)
		{
			return;
		}
		Matrix4x4[] bindposes = renderer.sharedMesh.bindposes;
		if (num < bindposes.Length && num2 < bindposes.Length)
		{
			float x = bindposes[num].inverse.lossyScale.x;
			if (x > 0.001f && x < 0.025f && !(Mathf.Abs(bindposes[num2].inverse.lossyScale.x - x) > 0.0001f))
			{
				Matrix4x4 matrix4x = bindposes[num] * bindposes[num2].inverse;
				Transform transform = new GameObject("Bridge.Nape").transform;
				transform.SetParent(head, worldPositionStays: false);
				transform.localPosition = (Vector3)matrix4x.GetColumn(3) * x;
				transform.localRotation = matrix4x.rotation;
				palette[num2] = transform;
				renderer.bones = palette;
			}
		}
	}

	private static StrandPair[] PairStyles(Transform head, Dictionary<string, int> ids, Transform[] proxy, List<Transform> roots)
	{
		List<StrandPair> list = new List<StrandPair>();
		Dictionary<string, List<Transform[]>> dictionary = Chains("Fight");
		Dictionary<string, List<Transform[]>> dictionary2 = Chains("Dorm");
		foreach (KeyValuePair<string, List<Transform[]>> item in dictionary)
		{
			if (!dictionary2.TryGetValue(item.Key, out var value) || item.Value.Count != value.Count)
			{
				continue;
			}
			for (int i = 0; i < value.Count; i++)
			{
				Transform[] array = item.Value[i];
				if (array.Length >= 2 && value[i].Length >= 2)
				{
					list.Add(new StrandPair
					{
						Mesh = array,
						Driver = value[i]
					});
				}
			}
		}
		return list.ToArray();
		Dictionary<string, List<Transform[]>> Chains(string branch)
		{
			Dictionary<string, List<Transform[]>> dictionary3 = new Dictionary<string, List<Transform[]>>();
			List<string> list2 = new List<string>(ids.Keys);
			list2.Sort(StringComparer.Ordinal);
			foreach (string item2 in list2)
			{
				if ((item2.StartsWith("Hair" + branch + "_", StringComparison.Ordinal) || item2.StartsWith("Bangs" + branch + "_", StringComparison.Ordinal)) && (uint)ids[item2] < proxy.Length)
				{
					Transform transform = proxy[ids[item2]];
					if ((bool)transform && !(transform.parent != head) && (!(branch == "Fight") || roots.Contains(transform)))
					{
						int num = item2.Length;
						while (num > 0 && char.IsDigit(item2[num - 1]))
						{
							num--;
						}
						if (num != item2.Length)
						{
							string text = item2.Substring(0, num);
							string key = text.Replace(branch, "");
							List<Transform> list3 = new List<Transform> { transform };
							while (list3.Count < 32)
							{
								Transform transform2 = null;
								foreach (string item3 in list2)
								{
									if (item3.Length > num && item3.StartsWith(text, StringComparison.Ordinal) && char.IsDigit(item3[num]) && (uint)ids[item3] < proxy.Length)
									{
										Transform transform3 = proxy[ids[item3]];
										if ((bool)transform3 && transform3.parent == list3[list3.Count - 1])
										{
											transform2 = transform3;
											break;
										}
									}
								}
								if (!transform2)
								{
									break;
								}
								list3.Add(transform2);
							}
							if (!dictionary3.TryGetValue(key, out var value2))
							{
								value2 = (dictionary3[key] = new List<Transform[]>());
							}
							value2.Add(list3.ToArray());
						}
					}
				}
			}
			return dictionary3;
		}
	}

	private void ApplySurfaceBindings(Transform room, Mesh[] meshLibrary)
	{
		string path = Path.Combine(_assetsDir, "bridge_surfaces.json");
		if (!File.Exists(path) || !_shaders.TryGetValue("ElmoLounge/RoomBakedGI_BridgeMeasured", out var value) || !value.isSupported)
		{
			_log?.LogWarning("[Bridge] Using legacy material bindings.");
			return;
		}
		SurfaceBindings surfaceBindings = JsonConvert.DeserializeObject<SurfaceBindings>(File.ReadAllText(path));
		Texture2D texture2D = null;
		string text = Path.Combine(_assetsDir, "bridge_spot.r16");
		long num = (File.Exists(text) ? new FileInfo(text).Length : 0);
		if ((num == 8388608 || num == 25165824 || num == 33554432) && SystemInfo.SupportsTextureFormat(TextureFormat.RHalf))
		{
			texture2D = new Texture2D(2048, (int)(num / 4096), TextureFormat.RHalf, mipChain: false, linear: true)
			{
				name = "Bridge.SpotDepth",
				filterMode = FilterMode.Point,
				wrapMode = TextureWrapMode.Clamp
			};
			texture2D.LoadRawTextureData(File.ReadAllBytes(text));
			texture2D.Apply(updateMipmaps: false, makeNoLongerReadable: true);
			_textures[texture2D.name] = texture2D;
		}
		Texture2D texture2D2 = null;
		string text2 = Path.Combine(_assetsDir, "bridge_color.bin");
		if (File.Exists(text2) && new FileInfo(text2).Length == 1048576)
		{
			texture2D2 = new Texture2D(64, 4096, TextureFormat.RGBA32, mipChain: false, linear: true)
			{
				name = "Bridge.HDRResponse",
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp
			};
			texture2D2.LoadRawTextureData(File.ReadAllBytes(text2));
			texture2D2.Apply(updateMipmaps: false, makeNoLongerReadable: true);
			_textures[texture2D2.name] = texture2D2;
			if (_tableLinear != null)
			{
				_tableLinear.SetTexture(RampMapId, texture2D2);
			}
		}
		Texture2D linearScreen = GetOrLoadTexture("BridgeMonitorLinear.rawtex");
		Texture2D texture2D3 = null;
		string text3 = Path.Combine(_assetsDir, "bridge_contact.r8");
		if (File.Exists(text3) && new FileInfo(text3).Length == 16777216 && SystemInfo.SupportsTextureFormat(TextureFormat.R8) && value != null)
		{
			texture2D3 = new Texture2D(4096, 4096, TextureFormat.R8, mipChain: true, linear: true)
			{
				name = "Bridge.CabinContact",
				filterMode = FilterMode.Trilinear,
				wrapMode = TextureWrapMode.Clamp,
				anisoLevel = 4
			};
			texture2D3.SetPixelData(File.ReadAllBytes(text3), 0);
			texture2D3.Apply(updateMipmaps: true, makeNoLongerReadable: true);
			_textures[texture2D3.name] = texture2D3;
		}
		int num2 = 0;
		int num3 = 0;
		int num4 = 0;
		SurfaceEntry[] instances = surfaceBindings.instances;
		foreach (SurfaceEntry surfaceEntry in instances)
		{
			Transform transform = room.Find(surfaceEntry.name);
			if (transform == null || surfaceEntry.mesh < 0 || surfaceEntry.mesh >= meshLibrary.Length)
			{
				continue;
			}
			Mesh mesh = meshLibrary[surfaceEntry.mesh];
			MeshFilter component = transform.GetComponent<MeshFilter>();
			MeshRenderer component2 = transform.GetComponent<MeshRenderer>();
			if (component == null || component2 == null || component.sharedMesh != mesh || mesh.subMeshCount != 1 || mesh.GetIndexCount(0) != surfaceEntry.triangles * 3 || component2.sharedMaterial == null)
			{
				continue;
			}
			Material sharedMaterial = component2.sharedMaterial;
			if (!sharedMaterial.name.StartsWith(surfaceEntry.material, StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			int[] triangles = mesh.GetTriangles(0);
			Dictionary<int, List<int>> dictionary = new Dictionary<int, List<int>>();
			for (int j = 0; j < surfaceEntry.runs.Length; j += 2)
			{
				int num5 = surfaceEntry.runs[j];
				int key = surfaceEntry.runs[j + 1];
				int num6 = ((j + 2 < surfaceEntry.runs.Length) ? surfaceEntry.runs[j + 2] : surfaceEntry.triangles);
				if (!dictionary.TryGetValue(key, out var value2))
				{
					value2 = (dictionary[key] = new List<int>());
				}
				for (int k = num5 * 3; k < num6 * 3; k++)
				{
					value2.Add(triangles[k]);
				}
			}
			if (dictionary.Sum((KeyValuePair<int, List<int>> x) => x.Value.Count) != triangles.Length)
			{
				continue;
			}
			Mesh mesh2 = UnityEngine.Object.Instantiate(mesh);
			_meshes.Add(mesh2);
			_finalizeStaticMeshes?.Add(mesh2);
			mesh2.name = mesh.name + "_perProbe";
			mesh2.subMeshCount = dictionary.Count;
			PrepareRoomVertices(surfaceEntry, mesh, mesh2, dictionary);
			Material[] array = new Material[dictionary.Count];
			int num7 = 0;
			foreach (KeyValuePair<int, List<int>> item in dictionary)
			{
				mesh2.SetTriangles(item.Value, num7, calculateBounds: false);
				array[num7] = sharedMaterial;
				if (item.Key >= 0)
				{
					SurfaceGroup surfaceGroup = surfaceBindings.groups[item.Key];
					Cubemap orLoadCubemap = GetOrLoadCubemap(surfaceGroup.probe);
					if (orLoadCubemap != null)
					{
						Material material = new Material(sharedMaterial)
						{
							shader = value,
							name = surfaceEntry.material + "@" + item.Key
						};
						_materials.Add(material);
						material.SetTexture("_SourceReflection", orLoadCubemap);
						if (texture2D3 != null && material.HasProperty("_SourceIrradiance"))
						{
							material.SetTexture("_SourceIrradiance", texture2D3);
						}
						if (texture2D != null)
						{
							material.SetTexture("_SourceSunDepth", texture2D);
						}
						SurfaceResponse value3 = null;
						surfaceBindings.response?.TryGetValue(material.name, out value3);
						material.SetFloat(TutorialId, value3?.slope ?? 1f);
						material.SetVector(OnHitColorId, ToVec3(value3?.bias, Vector3.zero));
						Vector3 position = StageRoot.transform.position;
						material.SetVector(TutorialColorId, new Vector4(position.x, position.y, position.z, 0f));
						material.SetVector(FinalTintId, new Vector4(surfaceGroup.smo[2], surfaceGroup.smo[1], surfaceGroup.smo[3], 0.5f));
						Vector4 vector = material.GetVector(AoeSelectColorId);
						vector.w = surfaceGroup.smo[0];
						material.SetVector(AoeSelectColorId, vector);
						bool flag = surfaceEntry.material == "s_Aimo_console_02";
						bool flag2 = surfaceEntry.material == "s_Aimo_fencel_02";
						bool num8 = surfaceEntry.material == "s_Aimo_table_01" && item.Key == 14 && texture2D2 != null;
						material.SetFloat(UseGiFlattenId, flag ? 2f : ((flag2 || surfaceGroup.rail != 0) ? 1f : 0f));
						if (num8)
						{
							material.SetTexture("_SourceColorLut", texture2D2);
							material.SetFloat(UseGiFlattenId, 6f);
						}
						if (flag)
						{
							BindMonitor(material);
						}
						material.SetFloat(ConcealLerpId, (surfaceEntry.material == "s_Aimo_machine_01") ? 1f : 0f);
						material.SetFloat(HoloIntensityId, surfaceGroup.gain);
						material.SetFloat(HoloWidthId, surfaceGroup.spot ? 1f : 0f);
						int[] array2 = new int[3] { BaseMapId, BumpMapId, RampMapId };
						foreach (int nameID in array2)
						{
							Texture texture = material.GetTexture(nameID);
							if (texture != null)
							{
								texture.anisoLevel = 9;
							}
						}
						if (flag2 || flag || surfaceGroup.rail != 0)
						{
							material.SetFloat(EnableHoloScanId, 1f);
							if (texture2D2 != null)
							{
								material.SetTexture("_SourceColorLut", texture2D2);
							}
							array2 = new int[4] { BaseMapId, BumpMapId, RampMapId, RmoTexId };
							foreach (int nameID2 in array2)
							{
								Texture texture2 = material.GetTexture(nameID2);
								if (texture2 != null)
								{
									texture2.anisoLevel = 9;
								}
							}
						}
						else
						{
							material.SetFloat(EnableHoloScanId, 0.11f);
						}
						material.SetFloat(EmissiveIntensityId, 0.72f);
						material.SetVector(HoloColorId, new Vector4(0.88f, 1f, 1.04f, 1f));
						if (surfaceEntry.material == "s_Aimo_floor_01a")
						{
							material.SetFloat(HoloIntensityId, surfaceGroup.gain * 0.016f);
							material.SetFloat(EmissiveIntensityId, 0.33f);
							material.SetFloat(EnableHoloScanId, 0.02f);
							material.SetVector(HoloColorId, new Vector4(1.02f, 0.96f, 0.92f, 1f));
						}
						if (surfaceEntry.material == "s_Aimo_floor_01")
						{
							material.SetFloat(EmissiveIntensityId, 0.66f);
							material.SetFloat(EnableHoloScanId, 0.24f);
						}
						if (surfaceGroup.deck != 0)
						{
							string key2 = surfaceEntry.material + "@" + 17;
							material.name = surfaceEntry.material + "@" + surfaceGroup.deck;
							if (surfaceBindings.response.TryGetValue(key2, out var value4))
							{
								material.SetFloat(TutorialId, value4.slope);
								material.SetVector(OnHitColorId, ToVec3(value4.bias, Vector3.zero));
							}
							material.SetTexture("_SourceColorLut", texture2D2);
							material.SetFloat(UseGiFlattenId, 4f);
							material.SetFloat(EnableHoloScanId, 1f);
						}
						if (DaisRail(surfaceEntry, item.Key))
						{
							material.SetFloat(UseGiFlattenId, (item.Key == 40) ? 8f : 7f);
							if (texture2D2 != null)
							{
								material.SetTexture("_SourceColorLut", texture2D2);
							}
							array2 = new int[3] { BaseMapId, BumpMapId, RampMapId };
							foreach (int nameID3 in array2)
							{
								Texture texture3 = material.GetTexture(nameID3);
								if (texture3 != null)
								{
									texture3.anisoLevel = 12;
								}
							}
						}
						if (sharedMaterial.GetVector(DissolveTexStId).x > 0.005f)
						{
							_floorMaterials.Add(new BridgeFloorMaterialEntry
							{
								Mat = material,
								Weight = 0.93f
							});
						}
						array[num7] = material;
						num3 += item.Value.Count / 3;
					}
				}
				if (array[num7] == sharedMaterial)
				{
					num4 += item.Value.Count / 3;
				}
				num7++;
			}
			component.sharedMesh = mesh2;
			component2.sharedMaterials = array;
			num2++;
		}
		Transform transform2 = room.Find("BR_0113_s_Aimo_fencel_05_01");
		MeshRenderer meshRenderer = ((transform2 != null) ? transform2.GetComponent<MeshRenderer>() : null);
		if (meshRenderer != null && meshRenderer.sharedMaterial != null && meshRenderer.sharedMaterial.name == "s_Aimo_console_02")
		{
			Cubemap orLoadCubemap2 = GetOrLoadCubemap("ReflectionProbe-0.rawcube");
			if (orLoadCubemap2 != null)
			{
				Material material2 = new Material(meshRenderer.sharedMaterial)
				{
					shader = value,
					name = "Bridge.Monitor"
				};
				_materials.Add(material2);
				material2.SetTexture("_SourceReflection", orLoadCubemap2);
				if (texture2D2 != null)
				{
					material2.SetTexture("_SourceColorLut", texture2D2);
				}
				material2.SetVector(TutorialColorId, StageRoot.transform.position);
				material2.SetFloat(UseGiFlattenId, 2f);
				BindMonitor(material2);
				material2.SetFloat(HoloIntensityId, 0.3931232f);
				material2.SetFloat(HoloWidthId, 1f);
				material2.SetFloat(EnableHoloScanId, 1f);
				material2.SetVector(AoeSelectColorId, new Vector4(0f, 0.43053007f, 1f, 1f));
				material2.SetVector(FinalTintId, Vector4.one);
				if (texture2D != null)
				{
					material2.SetTexture("_SourceSunDepth", texture2D);
				}
				meshRenderer.sharedMaterial = material2;
				_log?.LogInfo("[Bridge] Console monitor on unbaked SMOE path.");
			}
		}
		_log?.LogInfo($"[Bridge] Per-draw lighting: {num2} batches, {num3} matched and {num4} fallback triangles.");
		void BindMonitor(Material m)
		{
			if (linearScreen != null && m.GetTexture(BaseMapId)?.name == "s_aimo_console_02_d_76392.rawtex")
			{
				linearScreen.anisoLevel = 9;
				m.SetTexture(BaseMapId, linearScreen);
				m.SetFloat(UseGiFlattenId, 3f);
			}
		}
	}

	private bool IsLegacyTableEffect(BridgeVfxSpec s)
	{
		if (_tableLayers == null || s == null || string.IsNullOrEmpty(s.Name))
		{
			return false;
		}
		if (Mathf.Abs(s.Pos.x + 14.37f) > 0.65f || Mathf.Abs(s.Pos.z) > 0.55f || Mathf.Abs(s.Pos.y + 0.14f) > 0.55f)
		{
			return false;
		}
		switch (s.Name.Trim().ToLowerInvariant())
		{
		case "dian":
		case "map_1":
		case "map_2":
		case "hud_map":
		case "line (1)":
		case "line (2)":
		case "map":
		case "map_1 (1)":
		case "particle system":
		case "particle system (1)":
			return true;
		case "bian":
		case "glow_an":
			return _hasTableProjection;
		default:
			return false;
		}
	}

	private bool BuildMeasuredTable(Transform parent)
	{
		if (_tableLayers != null)
		{
			return true;
		}
		_shaders.TryGetValue("ElmoLounge/BridgeTableProjection", out var normal);
		_shaders.TryGetValue("ElmoLounge/BridgeTableGrid", out var add);
		bool dedicated = normal != null && add != null && normal.isSupported && add.isSupported;
		if (!dedicated)
		{
			_shaders.TryGetValue("ElmoLounge/Gfl2VfxAlpha", out normal);
			_shaders.TryGetValue("ElmoLounge/Gfl2VfxAdd", out add);
		}
		if (parent == null || normal == null || add == null || !normal.isSupported || !add.isSupported)
		{
			_log?.LogWarning("[ElmoMainMenu] Table shaders unavailable. Keeping the packaged table.");
			return false;
		}
		GameObject root = null;
		int count = _meshes.Count;
		int count2 = _materials.Count;
		try
		{
			Texture2D mask = Required("object_116_98192.rawtex");
			Texture2D gridNoise = Required("object_116_s_7501.rawtex");
			Texture2D main = Required("mask_014_re_57026.rawtex");
			root = new GameObject("BridgeTableProjection")
			{
				layer = 28
			};
			root.SetActive(value: false);
			root.transform.SetParent(parent, worldPositionStays: false);
			TableLayer[] layers = new TableLayer[dedicated ? 8 : 7];
			Vector3 vector = new Vector3(-14.375f, -0.242f, 0f);
			Vector3 world = parent.TransformPoint(vector);
			Vector4 unit = new Vector4(1f, 1f, 0f, 0f);
			Vector3 u = Vector3.forward * 2.177946f;
			Vector3 v = Vector3.right * 4.807198f;
			Vector4 tint = new Vector4(0f, 1.223529f, 1.498039f, 1f);
			Layer(4, "Table_LowerGrid", new Vector3(-14.37f, -0.23f, -0.031058f), u, v, new Color32(byte.MaxValue, byte.MaxValue, byte.MaxValue, 59), tint, main, mask, null, new Vector4(1f, 0.6f, 0f, 0f), new Vector4(5f, 5f, 0f, 0f), additive: true);
			Layer(5, "Table_UpperGrid", new Vector3(-14.37f, -0.17f, -0.031058f), u, v, new Color32(byte.MaxValue, byte.MaxValue, byte.MaxValue, 76), tint, main, mask, null, unit, new Vector4(3f, 2f, 0f, 0f), additive: true);
			if (dedicated)
			{
				Layer(7, "Table_Glass", vector, Vector3.forward * 2.218f, Vector3.right * 4.888f, new Color32(byte.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue), Vector4.one, _whiteTex, _whiteTex, null, unit, unit);
			}
			_tableLayers = layers;
			_hasTableProjection = dedicated;
			PrepareTableLinear(world);
			_regionParent = root.transform;
			_tableSeconds = 0f;
			ApplyTableTime(0f);
			root.SetActive(value: true);
			_log?.LogInfo("[ElmoMainMenu] Table: glass, rim and both floor grids. HDR projection=" + dedicated);
			return true;
			void Layer(int num, string name, Vector3 center, Vector3 vector2, Vector3 vector3, Color32 color, Vector4 vector4, Texture2D value, Texture2D value2, Texture2D aux, Vector4 mainST, Vector4 maskST, bool additive = false)
			{
				GameObject gameObject = new GameObject(name)
				{
					layer = 28
				};
				gameObject.transform.SetParent(root.transform, worldPositionStays: false);
				gameObject.transform.localPosition = center;
				Mesh mesh = new Mesh
				{
					name = name
				};
				_meshes.Add(mesh);
				vector2 *= 0.5f;
				vector3 *= 0.5f;
				mesh.vertices = new Vector3[4]
				{
					-vector2 - vector3,
					vector2 - vector3,
					vector2 + vector3,
					-vector2 + vector3
				};
				mesh.uv = new Vector2[4]
				{
					Vector2.zero,
					Vector2.right,
					Vector2.one,
					Vector2.up
				};
				mesh.colors32 = new Color32[4] { color, color, color, color };
				mesh.triangles = new int[6] { 0, 1, 2, 0, 2, 3 };
				mesh.RecalculateNormals();
				mesh.RecalculateBounds();
				mesh.UploadMeshData(markNoLongerReadable: true);
				gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
				int renderQueue = ((num == 7) ? 3018 : (3019 + num + ((num == 6) ? 1 : 0)));
				Material material = new Material(additive ? add : normal)
				{
					name = name,
					renderQueue = renderQueue
				};
				_materials.Add(material);
				material.SetTexture(BaseMapId, value);
				material.SetTexture(BumpMapId, value2);
				material.SetTexture(RmoTexId, aux ?? _whiteTex);
				material.SetTexture(DissolveTexId, additive ? gridNoise : _midGreyTex);
				material.SetTexture(RampMapId, _whiteTex);
				material.SetVector(BaseMapStId, mainST);
				material.SetVector(BumpMapStId, maskST);
				material.SetVector(RmoTexStId, unit);
				material.SetVector(DissolveTexStId, unit);
				material.SetVector(BaseColorId, vector4);
				material.SetVector(HoloColorId, Vector4.one);
				material.SetVector(FinalTintId, dedicated ? new Vector4(num, 0f, 0f, 0f) : Vector4.zero);
				material.SetVector(AoeSelectColorId, dedicated ? new Vector4(world.x, world.y, world.z, 1f) : Vector4.zero);
				material.SetFloat(ConcealLerpId, 0f);
				material.SetFloat(EmissiveIntensityId, 1f);
				material.SetFloat(DissolveIntensityId, additive ? 0.08f : 0f);
				material.SetFloat(EnableHoloScanId, 0f);
				material.SetFloat(HoloWidthId, 1f);
				material.SetFloat(UseRampMapId, 2f);
				MeshRenderer meshRenderer = gameObject.AddComponent<MeshRenderer>();
				meshRenderer.sharedMaterial = material;
				meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
				meshRenderer.receiveShadows = false;
				meshRenderer.lightProbeUsage = LightProbeUsage.Off;
				meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
				layers[num] = new TableLayer
				{
					Node = gameObject.transform,
					Surface = material,
					Tint = vector4
				};
			}
		}
		catch (Exception ex)
		{
			_tableLayers = null;
			_tableLinear = null;
			_tableDraws = null;
			_hasTableProjection = false;
			if (root != null)
			{
				root.SetActive(value: false);
				UnityEngine.Object.Destroy(root);
			}
			for (int i = count2; i < _materials.Count; i++)
			{
				UnityEngine.Object.Destroy(_materials[i]);
			}
			for (int j = count; j < _meshes.Count; j++)
			{
				UnityEngine.Object.Destroy(_meshes[j]);
			}
			_materials.RemoveRange(count2, _materials.Count - count2);
			_meshes.RemoveRange(count, _meshes.Count - count);
			_log?.LogWarning("[ElmoMainMenu] Keeping the packaged table. " + ex.Message);
			return false;
		}
		Texture2D Required(string name)
		{
			Texture2D orLoadTexture = GetOrLoadTexture(name);
			if (orLoadTexture == null)
			{
				throw new InvalidOperationException("Missing " + name);
			}
			return orLoadTexture;
		}
	}

	private void TickMeasuredTable()
	{
		if (_tableLayers != null)
		{
			_tableSeconds += Time.unscaledDeltaTime;
			ApplyTableTime(_tableSeconds);
		}
	}

	private static float GridEnvelope(float age)
	{
		return Mathf.Clamp01(Mathf.Min(age / 0.135f, (1f - age) / 0.174f));
	}

	private void ApplyTableTime(float t)
	{
		TableLayer[] tableLayers = _tableLayers;
		float phase = t + 284.07028f;
		float num = Mathf.Repeat(t / 3f + 3.95828f, 5f);
		float num2 = num * 0.2f;
		float cutoff = Mathf.Clamp01(Mathf.Max(1f - num2 / 0.0839f, (num2 - 0.853f) / 0.097f));
		float num3 = Mathf.Min(Mathf.InverseLerp(0.247f, 0.332f, num2), 1f - Mathf.InverseLerp(0.485f, 0.559f, num2));
		float num4 = 1f - 0.216f * num3;
		float num5 = GridEnvelope(Mathf.Repeat((t + 1.08f) / 6f, 1f));
		float num6 = GridEnvelope(Mathf.Repeat((t + 0.82f) / 2f, 1f));
		if (!TableLinearEnabled)
		{
			tableLayers[4].SetGain(num5);
			tableLayers[5].SetGain(num6);
		}
		SetTableLinearState(phase, num, cutoff, num4, num4 * 0.9490196f, num5 * 0.23137255f, num6 * 0.29803923f);
	}

	private void AttachChartLight()
	{
		if (_dockVistaActive && (bool)_region && (bool)StageRoot && _shaders.TryGetValue("ElmoLounge/BridgeChartAir", out var value) && (bool)value && value.isSupported)
		{
			_tableAir = new BridgeTableAir(StageRoot.transform, _region, value);
			TickChartLight();
			_log?.LogInfo("[Bridge] C06 A overhead and 64-sample deck shadows active.");
		}
	}

	private void TickChartLight()
	{
		if (_tableAir != null)
		{
			bool flag = DockLightingEnabled && (bool)_region && (bool)StageCamera && HoloFlightProgress < 0.9f;
			_tableAir.SetVisible(flag);
			if (flag)
			{
				_tableAir.Tick(StageCamera, _region.GetVector(FinalTintId));
			}
		}
	}

	private void PrepareTableLinear(Vector3 deck)
	{
		if (!_hasTableProjection || _tableLayers.Length != 8 || !_shaders.TryGetValue("ElmoLounge/BridgeTableLinear", out var value) || value == null || !value.isSupported)
		{
			return;
		}
		try
		{
			Texture2D value2 = Load("Effect", 256, 256);
			Texture2D value3 = Load("Grid", 512, 512);
			Texture2D value4 = Load("Cutoff", 64, 64);
			MeshRenderer[] array = new MeshRenderer[8];
			for (int i = 0; i < array.Length; i++)
			{
				if (_tableLayers[i] != null)
				{
					array[i] = _tableLayers[i].Node.GetComponent<MeshRenderer>();
					if (array[i] == null)
					{
						throw new InvalidOperationException("Missing table draw " + i);
					}
				}
			}
			Material material = new Material(value)
			{
				name = "Table_LinearComposite",
				renderQueue = 3024
			};
			_materials.Add(material);
			material.SetTexture(BaseMapId, _whiteTex);
			material.SetTexture(BumpMapId, value2);
			material.SetTexture(RmoTexId, value3);
			material.SetTexture(DissolveTexId, value4);
			material.SetTexture(RampMapId, _whiteTex);
			material.SetVector(AoeSelectColorId, new Vector4(deck.x, deck.y, deck.z, 0f));
			material.SetFloat(ConcealLerpId, 0f);
			material.SetVector(BumpMapStId, Vector4.zero);
			_tableEdges = new MaterialPropertyBlock[7];
			int[] array2 = new int[1] { 5 };
			foreach (int num in array2)
			{
				MaterialPropertyBlock materialPropertyBlock = new MaterialPropertyBlock();
				materialPropertyBlock.SetVector(AoeSelectColorId, new Vector4(deck.x, deck.y, deck.z, num + 1));
				_tableEdges[num] = materialPropertyBlock;
			}
			_tableDraws = array;
			_tableLinear = material;
			TableLinearEnabled = _requestTableLinear;
			_log?.LogInfo("[ElmoMainMenu] Table linear composite available, enabled=" + TableLinearEnabled);
		}
		catch (Exception ex)
		{
			if (_tableDraws != null)
			{
				for (int k = 4; k <= 5; k++)
				{
					_tableDraws[k].SetPropertyBlock(null);
					_tableDraws[k].sharedMaterial = _tableLayers[k].Surface;
					_tableDraws[k].enabled = true;
				}
				_tableDraws[7].sharedMaterial = _tableLayers[7].Surface;
			}
			_tableDraws = null;
			_tableLinear = null;
			_log?.LogWarning("[ElmoMainMenu] Using separate table layers: " + ex.Message);
		}
		Texture2D Load(string part, int width, int height)
		{
			Texture2D orLoadTexture = GetOrLoadTexture("BridgeTable_" + part + "Linear.rawtex");
			if (orLoadTexture == null || orLoadTexture.width != width || orLoadTexture.height != height || orLoadTexture.format != TextureFormat.RGBAHalf)
			{
				throw new InvalidOperationException("Missing or incompatible linear table texture " + part);
			}
			orLoadTexture.anisoLevel = 9;
			return orLoadTexture;
		}
	}

	private void SetTableLinearState(float phase, float pan, float cutoff, float contour, float flow, float lower, float upper)
	{
		TickRegion(phase, pan, cutoff, contour, flow);
		if (!(_tableLinear == null))
		{
			_tableLinear.SetVector(FinalTintId, new Vector4(0f, 0f, Mathf.Repeat(phase, 10f), Mathf.Repeat(pan, 1f)));
			_tableLinear.SetVector(BaseColorId, new Vector4(contour, flow, lower, upper));
			Vector3 vector = ((StageCamera != null) ? StageCamera.transform.forward : Vector3.zero);
			_tableLinear.SetVector(DissolveTexStId, new Vector4(cutoff, vector.x, vector.y, vector.z));
		}
	}

	private bool ApplyTableReference(int frame)
	{
		if (!_hasTableProjection || _tableLayers == null)
		{
			return false;
		}
		float num;
		float pan;
		float cutoff;
		float num2;
		float num3;
		float num4;
		float num5;
		switch (frame)
		{
		case 16834:
			num = 284.07028f;
			pan = 3.95828f;
			cutoff = 0f;
			num2 = 255f;
			num3 = 242f;
			num4 = 59f;
			num5 = 76f;
			break;
		case 9140:
			num = 154.4046f;
			pan = 4.53163f;
			cutoff = 0.54963f;
			num2 = 255f;
			num3 = 242f;
			num4 = 59f;
			num5 = 76f;
			break;
		case 16161:
			num = 272.6021f;
			pan = 0.13555f;
			cutoff = 0.67693f;
			num2 = 255f;
			num3 = 242f;
			num4 = 62f;
			num5 = 76f;
			break;
		case 4059:
			num = 67.131485f;
			pan = 0.37633f;
			cutoff = 0.10305f;
			num2 = 251f;
			num3 = 238f;
			num4 = 12f;
			num5 = 48f;
			break;
		case 2163:
			num = 34.245045f;
			pan = 0.86344f;
			cutoff = 0f;
			num2 = 206f;
			num3 = 195f;
			num4 = 59f;
			num5 = 76f;
			break;
		case 11172:
			num = 188.81999f;
			pan = 1.00267f;
			cutoff = 0f;
			num2 = 225f;
			num3 = 214f;
			num4 = 59f;
			num5 = 13f;
			break;
		case 7430:
			num = 125.51662f;
			pan = 0.05775f;
			cutoff = 0.86235f;
			num2 = 255f;
			num3 = 242f;
			num4 = 46f;
			num5 = 76f;
			break;
		case 2667:
			num = 43.024857f;
			pan = 2.81936f;
			cutoff = 0f;
			num2 = 255f;
			num3 = 242f;
			num4 = 59f;
			num5 = 76f;
			break;
		default:
			return false;
		}
		TableLayer[] tableLayers = _tableLayers;
		tableLayers[4].Surface.SetVector(BaseMapStId, new Vector4(1f, 0.6f, 0f, Mathf.Repeat(0.4f * num, 1f)));
		tableLayers[5].Surface.SetVector(BaseMapStId, new Vector4(1f, 1f, 0f, Mathf.Repeat(0.4f * num, 1f)));
		tableLayers[4].SetGain(num4 / 59f);
		tableLayers[5].SetGain(num5 / 76f);
		SetTableLinearState(num, pan, cutoff, num2 / 255f, num3 / 255f, num4 / 255f, num5 / 255f);
		return true;
	}

	internal static void InstallVisibleOutfits(Harmony harmony)
	{
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		foreach (Assembly obj in assemblies)
		{
			Type type = obj.GetType("Gfl2.Destroyer.WardrobeCatalog", throwOnError: false);
			Type type2 = obj.GetType("Gfl2.Destroyer.AppearancePack", throwOnError: false);
			if (!(type == null) && !(type2 == null))
			{
				FieldInfo field = type2.GetField("MaterialOwner", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
				Type type3 = typeof(HashSet<>).MakeGenericType(type2);
				MethodInfo methodInfo = type.GetMethod("Retain", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[3]
				{
					type3,
					typeof(bool),
					typeof(HashSet<string>)
				}, null) ?? type.GetMethod("Retain", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[2]
				{
					type3,
					typeof(bool)
				}, null);
				if (!(field == null) && !(field.FieldType != type2) && !(methodInfo == null) && !methodInfo.IsStatic)
				{
					MethodInfo method = typeof(BridgeSceneStage).GetMethod("IncludeActiveVariants", BindingFlags.Static | BindingFlags.NonPublic);
					harmony.Patch(methodInfo, new HarmonyMethod(method.MakeGenericMethod(type2))
					{
						priority = 0
					});
					_variantOwner = field;
					Plugin.Log?.LogInfo("[Bridge] Local outfit meshes participate in wardrobe retention");
				}
				break;
			}
		}
	}

	private static void IncludeActiveVariants<T>(object __instance, ref HashSet<T> __0) where T : class
	{
		BridgeSceneStage localStage = Plugin.LocalStage;
		if (!localStage || !localStage.StageRoot || !localStage.StageRoot.activeInHierarchy || __0 == null)
		{
			return;
		}
		HashSet<T> hashSet = null;
		for (int i = -1; i < localStage._escortActors.Length; i++)
		{
			SpawnedDollActor spawnedDollActor = ((i < 0) ? localStage._adjutantActor : localStage._escortActors[i]);
			if (spawnedDollActor != null && __instance == spawnedDollActor.Catalog && spawnedDollActor.Variant is T item && (bool)spawnedDollActor.Root && !__0.Contains(item))
			{
				if (hashSet == null)
				{
					hashSet = new HashSet<T>(__0, __0.Comparer);
				}
				hashSet.Add(item);
			}
		}
		if (hashSet != null)
		{
			__0 = hashSet;
		}
	}

	private int CalibrateWindowParticles(bool cardsForDock)
	{
		if (!_shaders.TryGetValue("ElmoLounge/BridgeDust", out var value) || value == null || !value.isSupported)
		{
			return 0;
		}
		int num = 0;
		foreach (ParticleSystem vfxParticle in _vfxParticles)
		{
			if (vfxParticle == null || !vfxParticle.name.StartsWith("VFX_lizi", StringComparison.Ordinal))
			{
				continue;
			}
			ParticleSystemRenderer component = vfxParticle.GetComponent<ParticleSystemRenderer>();
			if (component == null || component.sharedMaterial == null)
			{
				continue;
			}
			Material sharedMaterial = component.sharedMaterial;
			Texture texture = sharedMaterial.GetTexture(BaseMapId);
			if (texture == null)
			{
				continue;
			}
			bool flag = texture.name.StartsWith("glow_024_a_", StringComparison.OrdinalIgnoreCase);
			if (flag || texture.name.StartsWith("glow_028_", StringComparison.OrdinalIgnoreCase))
			{
				bool flag2 = StageRoot.transform.InverseTransformPoint(vfxParticle.transform.position).x < -2.5f;
				vfxParticle.Stop(withChildren: false, ParticleSystemStopBehavior.StopEmittingAndClear);
				if (!flag2 && cardsForDock)
				{
					vfxParticle.transform.SetPositionAndRotation(StageRoot.transform.TransformPoint(flag ? new Vector3(-12f, 0.95f, 1f) : new Vector3(-6.8f, 0.94f, 0.65f)), StageRoot.transform.rotation);
					ParticleSystem.ShapeModule shape = vfxParticle.shape;
					shape.enabled = true;
					shape.shapeType = ParticleSystemShapeType.Box;
					shape.scale = (flag ? new Vector3(3.6f, 2.9f, 8.4f) : new Vector3(2f, 2f, 4.6f));
					shape.position = Vector3.zero;
					shape.rotation = Vector3.zero;
				}
				ParticleSystem.MainModule main = vfxParticle.main;
				main.startSize3D = false;
				main.prewarm = true;
				main.startDelay = 0f;
				main.loop = true;
				main.startLifetime = (flag ? new ParticleSystem.MinMaxCurve(2f, 4f) : new ParticleSystem.MinMaxCurve(1f, 2f));
				main.startSize = (flag ? new ParticleSystem.MinMaxCurve(0.018f, 0.134f) : new ParticleSystem.MinMaxCurve(0.105f, 0.64f));
				if (!flag2 && cardsForDock)
				{
					main.startSize = (flag ? new ParticleSystem.MinMaxCurve(0.032f, 0.14f) : new ParticleSystem.MinMaxCurve(0.086f, 0.34f));
				}
				main.startColor = (flag ? new ParticleSystem.MinMaxGradient(new Color32(31, 23, 15, 60), new Color32(45, 34, 22, 177)) : new ParticleSystem.MinMaxGradient(new Color32(32, 25, 24, 8), new Color32(47, 33, 34, 29)));
				main.maxParticles = ((!flag) ? 18 : (flag2 ? 316 : 107));
				ParticleSystem.EmissionModule emission = vfxParticle.emission;
				emission.SetBursts(new ParticleSystem.Burst[0]);
				emission.rateOverTime = ((!flag) ? 7f : (flag2 ? 93f : 31f));
				ParticleSystem.SizeOverLifetimeModule sizeOverLifetime = vfxParticle.sizeOverLifetime;
				sizeOverLifetime.enabled = flag;
				if (flag)
				{
					sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.02f), new Keyframe(0.27f, 1f), new Keyframe(0.59f, 0.87f), new Keyframe(1f, 0f)));
				}
				component.maxParticleSize = (flag ? 0.034f : 0.092f);
				sharedMaterial.shader = value;
				sharedMaterial.renderQueue = (flag ? 3030 : 3029);
				sharedMaterial.SetTexture(BaseMapId, texture);
				sharedMaterial.SetVector(BaseColorId, flag ? new Vector4(8.47419f, 8.47419f, 8.47419f, 1f) : new Vector4(1.1545f, 1.1913f, 1.73585f, 1f));
				sharedMaterial.SetVector(FinalTintId, new Vector4(flag ? 1f : 0f, cardsForDock ? 1 : 0, StageRoot.transform.position.y, 0f));
				sharedMaterial.SetFloat(ConcealLerpId, 0f);
				vfxParticle.Play(withChildren: false);
				num++;
			}
		}
		return num;
	}

	private void AttachDockCards(Shader vista)
	{
		MeshRenderer[] array = new MeshRenderer[3];
		Texture2D[] array2 = new Texture2D[3];
		string[] array3 = new string[3] { "west", "front", "east" };
		string[] array4 = new string[3] { "BR_0110_", "BR_0111_", "BR_0112_" };
		MeshRenderer[] componentsInChildren = StageRoot.GetComponentsInChildren<MeshRenderer>(includeInactive: true);
		foreach (MeshRenderer meshRenderer in componentsInChildren)
		{
			for (int j = 0; j < array4.Length; j++)
			{
				if (meshRenderer.name.StartsWith(array4[j], StringComparison.Ordinal) && meshRenderer.sharedMaterial != null && meshRenderer.sharedMaterial.shader == vista)
				{
					array[j] = meshRenderer;
				}
			}
		}
		for (int k = 0; k < 3; k++)
		{
			array2[k] = GetOrLoadTexture("BridgeDock_" + array3[k] + ".rawtex");
			if (!array[k] || !array2[k] || array2[k].width < 1024 || array2[k].mipmapCount < 2)
			{
				_log?.LogWarning("[Bridge] Incomplete dock exterior, retaining the original panorama. Missing " + array3[k]);
				return;
			}
		}
		for (int l = 0; l < 3; l++)
		{
			Material material = new Material(array[l].sharedMaterial)
			{
				name = "Bridge.Dock." + array3[l]
			};
			_materials.Add(material);
			material.SetTexture(BaseMapId, array2[l]);
			material.SetVector(BaseMapStId, new Vector4(1f, 1f, 0f, 0f));
			material.SetVector(BaseColorId, Vector4.one);
			material.SetVector(FinalTintId, new Vector4((l == 1) ? 1 : 0, 1f, l switch
			{
				1 => 18.27f,
				0 => 6.43f,
				_ => 18.23f,
			}, 1f));
			material.SetVector(BumpMapStId, Vector4.zero);
			array[l].sharedMaterial = material;
		}
		_dockPanes = array;
		Transform transform = array[2].transform;
		transform.position += transform.TransformVector(Vector3.forward * 0.08f);
		Vector3 localScale = transform.localScale;
		localScale.z *= 1.16f;
		transform.localScale = localScale;
		_dockVistaActive = true;
		_log?.LogInfo("[Bridge] Drydock cards 3/3: west, front, east.");
	}

	private void CalibrateBridgeWindows()
	{
		if (StageRoot == null)
		{
			return;
		}
		Transform transform = StageRoot.transform;
		if (!_shaders.TryGetValue("ElmoLounge/BridgeVista", out var value) || value == null || !value.isSupported || !_shaders.TryGetValue("ElmoLounge/BridgeShaft", out var value2) || value2 == null || !value2.isSupported)
		{
			_log?.LogWarning("[ElmoMainMenu] Window shaders unavailable. Keeping packaged window materials.");
			return;
		}
		int num = 0;
		int num2 = 0;
		MeshRenderer[] componentsInChildren = StageRoot.GetComponentsInChildren<MeshRenderer>(includeInactive: true);
		foreach (MeshRenderer meshRenderer in componentsInChildren)
		{
			Material sharedMaterial = meshRenderer.sharedMaterial;
			if (sharedMaterial == null)
			{
				continue;
			}
			bool flag = sharedMaterial.name == "s_slg_commandRoom_lit_BG_02";
			if (flag || sharedMaterial.name == "s_slg_commandRoom_lit_BG_01")
			{
				Texture texture = sharedMaterial.GetTexture(BaseMapId);
				if (!(texture == null) && texture.name.StartsWith("MP_05_", StringComparison.OrdinalIgnoreCase))
				{
					sharedMaterial.shader = value;
					sharedMaterial.renderQueue = 2000;
					sharedMaterial.SetTexture(BaseMapId, texture);
					sharedMaterial.SetVector(BaseMapStId, new Vector4(1f, 1f, 0f, 0f));
					sharedMaterial.SetVector(BaseColorId, flag ? new Vector4(13.76636f, 13.76636f, 13.69428f, 1f) : new Vector4(2.14355f, 2.14355f, 2.13232f, 1f));
					sharedMaterial.SetVector(FinalTintId, new Vector4(flag ? 1 : 0, 0f, 0f, 0f));
					sharedMaterial.SetFloat(ConcealLerpId, 0f);
					num++;
				}
			}
			else
			{
				if (!meshRenderer.name.StartsWith("VFXMesh_light_CM", StringComparison.Ordinal))
				{
					continue;
				}
				Texture texture2 = sharedMaterial.GetTexture(BaseMapId);
				if (texture2 == null || !texture2.name.StartsWith("line_000n3_", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				WindowShaft[] windowShafts = WindowShafts;
				for (int j = 0; j < windowShafts.Length; j++)
				{
					WindowShaft windowShaft = windowShafts[j];
					if (meshRenderer.name != windowShaft.Node)
					{
						continue;
					}
					MeshFilter component = meshRenderer.GetComponent<MeshFilter>();
					if (component == null || component.sharedMesh == null || !component.sharedMesh.isReadable)
					{
						break;
					}
					Vector3[] vertices = component.sharedMesh.vertices;
					if (vertices.Length != 0)
					{
						Matrix4x4 matrix4x = transform.worldToLocalMatrix * meshRenderer.transform.localToWorldMatrix;
						Bounds bounds = new Bounds(matrix4x.MultiplyPoint3x4(vertices[0]), Vector3.zero);
						for (int k = 1; k < vertices.Length; k++)
						{
							bounds.Encapsulate(matrix4x.MultiplyPoint3x4(vertices[k]));
						}
						meshRenderer.transform.position += transform.TransformVector(windowShaft.Center - bounds.center);
						sharedMaterial.shader = value2;
						sharedMaterial.renderQueue = windowShaft.Queue;
						sharedMaterial.SetTexture(BaseMapId, texture2);
						sharedMaterial.SetVector(BaseMapStId, new Vector4(0.88f, 0.5f, 0.11f, 0.22f));
						sharedMaterial.SetVector(BaseColorId, windowShaft.Tint);
						float num3 = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(10f, 21f, 0f - windowShaft.Center.x));
						sharedMaterial.SetVector(FinalTintId, new Vector4(1.49804f, 1.41176f, 1.29412f, 0.68f + 0.23f * num3));
						sharedMaterial.SetFloat(ConcealLerpId, 0f);
						num2++;
					}
					break;
				}
			}
		}
		if (_skyDomeRenderer != null && _skyDomeRenderer.sharedMaterial != null)
		{
			Material sharedMaterial2 = _skyDomeRenderer.sharedMaterial;
			if (sharedMaterial2.shader != null && sharedMaterial2.shader.name == "ElmoLounge/Gfl2Skybox")
			{
				sharedMaterial2.SetVector(BaseColorId, new Vector4(0.9002f, 0.9098f, 0.8431f, 1f));
				sharedMaterial2.SetVector(AoeSelectColorId, new Vector4(1f, 0.9978f, 0.8868f, 1f));
				sharedMaterial2.SetVector(FinalTintId, new Vector4(4.6425757f, -0.22f, 0.36f, 2.297397f));
			}
		}
		if (num == 3)
		{
			AttachDockCards(value);
		}
		int num4 = CalibrateWindowParticles(_dockVistaActive);
		_log?.LogInfo($"[ElmoMainMenu] Bridge windows: {num}/3 exterior cards, {num2}/9 light shafts. Dust volumes: {num4}/4.");
	}
}
