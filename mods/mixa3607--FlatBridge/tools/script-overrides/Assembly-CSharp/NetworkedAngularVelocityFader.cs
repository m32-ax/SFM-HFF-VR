using System.Reflection;
using Multiplayer;
using UnityEngine;

[RequireComponent(typeof(NetIdentity))]
public class NetworkedAngularVelocityFader : AngularVelocityFader, INetBehavior
{
	private static readonly FieldInfo RigidbodyField =
		typeof(AngularVelocityFader).GetField("rigidbody", BindingFlags.Instance | BindingFlags.NonPublic);
	private static readonly FieldInfo LoopAudioSourceField =
		typeof(AngularVelocityFader).GetField("loopAudioSource", BindingFlags.Instance | BindingFlags.NonPublic);
	private static readonly FieldInfo VolumeMultiplierField =
		typeof(AngularVelocityFader).GetField("volumeMultiplier", BindingFlags.Instance | BindingFlags.NonPublic);
	private static readonly FieldInfo SoundEnabledField =
		typeof(AngularVelocityFader).GetField("soundEnabled", BindingFlags.Instance | BindingFlags.NonPublic);

	private readonly NetFloat angularVelocityEncoder = new NetFloat(8f, 12, 4, 8);

	private float networkedAngularVelocityMagnitude;

	private float GetCurrentAngularVelocityMagnitude()
	{
		var rb = RigidbodyField != null ? RigidbodyField.GetValue(this) as Rigidbody : null;
		return rb != null ? rb.angularVelocity.magnitude : 0f;
	}

	private void ApplyClientAudioVolume(float mag)
	{
		// Base AngularVelocityFader.Update() is private in VR; keep soundEnabled=false on clients so local rigidbody does not overwrite networked audio.
		if (SoundEnabledField != null)
		{
			SoundEnabledField.SetValue(this, false);
		}
		var src = LoopAudioSourceField != null ? LoopAudioSourceField.GetValue(this) as AudioSource : null;
		if (src != null)
		{
			var mult = VolumeMultiplierField != null ? (float)VolumeMultiplierField.GetValue(this) : 0.6f;
			src.volume = Mathf.Clamp(mag, 0f, 1f) * mult;
		}
	}

	public void StartNetwork(NetIdentity identity)
	{
	}

	public void ResetState(int checkpoint, int subObjectives)
	{
	}

	public void CollectState(NetStream stream)
	{
		angularVelocityEncoder.CollectState(stream, GetCurrentAngularVelocityMagnitude());
	}

	public void ApplyState(NetStream state)
	{
		networkedAngularVelocityMagnitude = angularVelocityEncoder.ApplyState(state);
		if (NetGame.isClient || ReplayRecorder.isPlaying)
		{
			ApplyClientAudioVolume(networkedAngularVelocityMagnitude);
		}
	}

	public void ApplyLerpedState(NetStream state0, NetStream state1, float mix)
	{
		networkedAngularVelocityMagnitude = angularVelocityEncoder.ApplyLerpedState(state0, state1, mix);
		if (NetGame.isClient || ReplayRecorder.isPlaying)
		{
			ApplyClientAudioVolume(networkedAngularVelocityMagnitude);
		}
	}

	public void CalculateDelta(NetStream state0, NetStream state1, NetStream delta)
	{
		angularVelocityEncoder.CalculateDelta(state0, state1, delta);
	}

	public void AddDelta(NetStream state0, NetStream delta, NetStream result)
	{
		angularVelocityEncoder.AddDelta(state0, delta, result);
	}

	public int CalculateMaxDeltaSizeInBits()
	{
		return angularVelocityEncoder.CalculateMaxDeltaSizeInBits();
	}

	public void SetMaster(bool isMaster)
	{
	}
}
