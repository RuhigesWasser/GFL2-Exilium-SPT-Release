using EFT;
using EFT.Interactive;
using UnityEngine;

namespace Gfl2.Destroyer;

internal struct EchelonAimPreview
{
	public bool Valid;

	public string Failure;

	public bool HasRawHit;

	public Vector3 RawHitPoint;

	public Vector3 ResolvedPoint;

	public bool SnappedFromWall;

	public float DistanceMeters;

	public Player AimedEnemy;

	public Vector3 EnemyLockPoint;

	public Door AimedDoor;
}
