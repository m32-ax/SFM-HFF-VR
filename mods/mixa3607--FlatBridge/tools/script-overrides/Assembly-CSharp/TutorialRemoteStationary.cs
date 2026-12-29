using System.Reflection;
using HumanAPI;
using Multiplayer;

public class TutorialRemoteStationary : Node, INetBehavior
{
	private static readonly FieldInfo InTransitionField =
		typeof(TutorialScreen).GetField("inTransition", BindingFlags.Instance | BindingFlags.NonPublic);
	private static readonly MethodInfo ShowMethod =
		typeof(TutorialScreen).GetMethod("Show", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, System.Type.EmptyTypes, null);
	private static readonly MethodInfo HideMethod =
		typeof(TutorialScreen).GetMethod("Hide", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, System.Type.EmptyTypes, null);

	public TutorialScreen screen;

	public NodeOutput isPlaying;

	public void Update()
	{
		if (!NetGame.isClient && screen != null && isPlaying != null)
		{
			var inTrans = InTransitionField != null && (bool)InTransitionField.GetValue(screen);
			isPlaying.SetValue((screen.isVisible || inTrans) ? 1 : 0);
		}
	}

	public void Show(string videoName)
	{
		if (screen == null) return;
		if (!string.IsNullOrEmpty(videoName))
			screen.videoName = videoName;
		if (!NetGame.isClient)
			ShowMethod?.Invoke(screen, null);
	}

	public void Show()
	{
		if (!NetGame.isClient && screen != null)
			ShowMethod?.Invoke(screen, null);
	}

	public void Hide()
	{
		if (!NetGame.isClient && screen != null)
			HideMethod?.Invoke(screen, null);
	}

	public void ResetState(int checkpoint, int subObjectives)
	{
		gameObject.SetActive(true);
	}

	public void StartNetwork(NetIdentity identity)
	{
	}

	public void SetMaster(bool isMaster)
	{
	}

	public void CollectState(NetStream stream)
	{
		NetBoolEncoder.CollectState(stream, screen != null && screen.isVisible);
	}

	private void ApplyScreen(bool show)
	{
		if (screen == null || show == screen.isVisible)
			return;
		if (show)
		{
			if (!string.IsNullOrEmpty(screen.videoName))
				ShowMethod?.Invoke(screen, null);
		}
		else
		{
			HideMethod?.Invoke(screen, null);
		}
	}

	public void ApplyState(NetStream state)
	{
		ApplyScreen(NetBoolEncoder.ApplyState(state));
	}

	public void ApplyLerpedState(NetStream state0, NetStream state1, float mix)
	{
		ApplyScreen(NetBoolEncoder.ApplyLerpedState(state0, state1, mix));
	}

	public void CalculateDelta(NetStream state0, NetStream state1, NetStream delta)
	{
		NetBoolEncoder.CalculateDelta(state0, state1, delta);
	}

	public void AddDelta(NetStream state0, NetStream delta, NetStream result)
	{
		NetBoolEncoder.AddDelta(state0, delta, result);
	}

	public int CalculateMaxDeltaSizeInBits()
	{
		return NetBoolEncoder.CalculateMaxDeltaSizeInBits();
	}
}
