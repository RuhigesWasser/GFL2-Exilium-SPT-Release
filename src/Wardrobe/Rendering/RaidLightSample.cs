using System;
using UnityEngine;

namespace Gfl2.Destroyer.Rendering;

[Serializable]
internal sealed class RaidLightSample
{
	public int version = 1;

	public int surfaceResponse;

	public bool hasDisplayGrade;

	public bool displayOwnsTone;

	public float hour;

	public float cloud;

	public float indoors;

	public float sky;

	public float visibility;

	public Vector2 highlightRange;

	public Vector3 key;

	public Vector3 direction;

	public Vector3 cast;

	public float[] irradiance = new float[27];

	public float[] weights;

	public Vector4[] position = new Vector4[4];

	public Vector4[] color = new Vector4[4];

	public Vector4[] attenuation = new Vector4[4];

	public Vector4[] spotDirection = new Vector4[4];
}
