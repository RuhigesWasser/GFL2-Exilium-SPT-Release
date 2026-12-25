using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.MainMenu;

internal sealed class BridgeInk : MonoBehaviour, IMaterialModifier
{
	private static readonly int Main = Shader.PropertyToID("_MainTex");

	private static readonly int Clock = Shader.PropertyToID("_BaseColor");

	private static readonly int Grid = Shader.PropertyToID("_FinalTint");

	private static readonly int Basis = Shader.PropertyToID("_AoeSelectColor");

	private static readonly int Damage = Shader.PropertyToID("_DissolveTex");

	private static readonly int Centre = Shader.PropertyToID("_HolographicColor");

	private static readonly int RotationU = Shader.PropertyToID("_TutorialColor");

	private static readonly int RotationV = Shader.PropertyToID("_OnHitColor");

	private Material _film;

	private Graphic _graphic;

	private int _layer;

	private bool _glyph;

	private bool _childrenDirty;

	internal int Layer => _layer;

	private void OnTransformChildrenChanged()
	{
		_childrenDirty = true;
	}

	internal bool RecheckAtlas()
	{
		if (!_childrenDirty || !(_graphic is TextMeshProUGUI))
		{
			return false;
		}
		_childrenDirty = false;
		return true;
	}

	internal void Bind(Graphic target, int layer)
	{
		_layer = layer;
		_graphic = target;
		_glyph = target is TextMeshProUGUI || target is TMP_SubMeshUI;
		_childrenDirty = target is TextMeshProUGUI;
	}

	public Material GetModifiedMaterial(Material original)
	{
		if (!_film || !original || !base.isActiveAndEnabled)
		{
			return original;
		}
		if (_glyph)
		{
			if (!original.HasProperty(Main) || !original.HasProperty("_GradientScale"))
			{
				return original;
			}
			Texture texture = original.GetTexture(Main);
			if (!texture)
			{
				return original;
			}
			if (_film.GetTexture(Main) != texture)
			{
				_film.SetTexture(Main, texture);
			}
		}
		return _film;
	}

	internal void Pump(Shader program, Vector4 grid, Vector4 basis, Texture state, Vector4 clock, BridgeSheet sheet)
	{
		if ((bool)_graphic)
		{
			if (!_film)
			{
				_film = new Material(program)
				{
					hideFlags = HideFlags.DontSave,
					name = "Bridge.Emission." + _graphic.name
				};
				_film.SetTexture(Main, _graphic.mainTexture);
				_film.SetTexture(Damage, state);
				_graphic.SetMaterialDirty();
			}
			else if (!_glyph && _film.GetTexture(Main) != _graphic.mainTexture)
			{
				_film.SetTexture(Main, _graphic.mainTexture);
			}
			clock.y = _layer;
			_film.SetVector(Clock, clock);
			_film.SetVector(Grid, grid);
			_film.SetVector(Basis, basis);
			_film.SetVector(Centre, sheet.ClipOrigin);
			_film.SetVector(RotationU, sheet.ClipX);
			_film.SetVector(RotationV, sheet.ClipY);
		}
	}

	private void OnDestroy()
	{
		if ((bool)_film)
		{
			Object.Destroy(_film);
		}
	}
}
