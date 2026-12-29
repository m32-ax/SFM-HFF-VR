using HumanAPI;
using UnityEngine;

public class SignalToShatter : Node
{
	public NodeInput input;

	[SerializeField]
	private ShatterBase objectToShatter;

	public override void Process()
	{
		base.Process();
		if (input != null && input.value >= 0.5f && objectToShatter != null && !objectToShatter.shattered)
		{
			objectToShatter.ShatterLocal(objectToShatter.transform.position, Vector3.zero);
		}
	}
}
