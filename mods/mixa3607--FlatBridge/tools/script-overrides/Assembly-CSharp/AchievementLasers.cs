using UnityEngine;

public class AchievementLasers : MonoBehaviour, IReset
{
	public static bool HasTriggeredLasers;

	public void ResetState(int checkpoint, int subObjectives)
	{
		if (checkpoint == 0 && subObjectives == 0)
		{
			HasTriggeredLasers = false;
		}
	}

	public void OnTriggerEnter(Collider other)
	{
		// ACH_MUSEUM_LASERS does not exist in VR Achievement enum; track trigger state only.
		if (!HasTriggeredLasers)
		{
			HasTriggeredLasers = true;
		}
	}
}
