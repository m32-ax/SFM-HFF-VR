using System.Reflection;
using Multiplayer;
using UnityEngine;

public class NetworkedLinearVelocityFader : LinearVelocityFader, INetBehavior
{
	private static readonly FieldInfo LoopAudioSourceField =
		typeof(LinearVelocityFader).GetField("loopAudioSource", BindingFlags.Instance | BindingFlags.NonPublic);
	private static readonly FieldInfo TailAudioSourceField =
		typeof(LinearVelocityFader).GetField("tailAudioSource", BindingFlags.Instance | BindingFlags.NonPublic);
	private static readonly FieldInfo SoundEnabledField =
		typeof(LinearVelocityFader).GetField("soundEnabled", BindingFlags.Instance | BindingFlags.NonPublic);

	private readonly NetFloat volumeEncoder = new NetFloat(1f, 8, 3, 6);

	private NetIdentity identity;

	private uint tailEvent;

	private AudioSource GetLoopAudioSource()
	{
		return LoopAudioSourceField != null ? LoopAudioSourceField.GetValue(this) as AudioSource : null;
	}

	private void SuppressClientBaseUpdate()
	{
		// Base LinearVelocityFader.Update() is private in VR; keeping soundEnabled=false prevents it from overwriting networked volume on clients.
		if ((NetGame.isClient || ReplayRecorder.isPlaying) && SoundEnabledField != null)
		{
			SoundEnabledField.SetValue(this, false);
		}
	}

	private void PlayTailAudio()
	{
		var tail = TailAudioSourceField != null ? TailAudioSourceField.GetValue(this) as AudioSource : null;
		if (tail != null)
		{
			tail.Play();
		}
	}

	public void StartNetwork(NetIdentity netIndentity)
	{
		identity = netIndentity;
		tailEvent = netIndentity.RegisterEvent(OnTail);
	}

	private void OnTail(NetStream stream)
	{
		PlayTailAudio();
	}

	public void CollectState(NetStream stream)
	{
		var src = GetLoopAudioSource();
		volumeEncoder.CollectState(stream, src != null ? src.volume : 0f);
	}

	public void ApplyState(NetStream state)
	{
		SuppressClientBaseUpdate();
		var vol = volumeEncoder.ApplyState(state);
		var src = GetLoopAudioSource();
		if (src != null)
		{
			src.volume = vol;
		}
	}

	public void ApplyLerpedState(NetStream state0, NetStream state1, float mix)
	{
		SuppressClientBaseUpdate();
		var vol = volumeEncoder.ApplyLerpedState(state0, state1, mix);
		var src = GetLoopAudioSource();
		if (src != null)
		{
			src.volume = vol;
		}
	}

	public void CalculateDelta(NetStream state0, NetStream state1, NetStream delta)
	{
		volumeEncoder.CalculateDelta(state0, state1, delta);
	}

	public void AddDelta(NetStream state0, NetStream delta, NetStream result)
	{
		volumeEncoder.AddDelta(state0, delta, result);
	}

	public int CalculateMaxDeltaSizeInBits()
	{
		return volumeEncoder.CalculateMaxDeltaSizeInBits();
	}

	public void SetMaster(bool isMaster)
	{
	}

	public void ResetState(int checkpoint, int subObjectives)
	{
	}
}
