using UnityEngine;

public class SceneCameraFeatures : MonoBehaviour
{
	[Header("Player Game Camera")]
	[SerializeField]
	private bool useWallDistanceForNearClip;

	private void Start()
	{
		// VR CameraController3 does not expose Flat's useWallDistance property; keep serialized field only.
		_ = useWallDistanceForNearClip;
	}
}
