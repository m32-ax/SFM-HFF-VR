using UnityEngine;

/// <summary>
///     Flat Human Fall Flat's <c>Shard</c> helper type, renamed so it does not collide with VR's older <c>Shard</c>.
/// </summary>
internal class FlatCompatShard
{
	public Mesh visualShape { get; private set; }

	public Mesh[] convexColliderShape { get; private set; }

	public FlatCompatShard(Mesh visualShape)
	{
		this.visualShape = visualShape;
		convexColliderShape = new Mesh[1] { visualShape };
	}

	public FlatCompatShard(Mesh visualShape, Mesh[] convexColliderShape)
	{
		this.visualShape = visualShape;
		this.convexColliderShape = convexColliderShape;
	}
}
