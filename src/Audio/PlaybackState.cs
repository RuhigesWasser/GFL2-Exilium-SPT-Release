namespace Gfl2.ElmoAudio;

public sealed class PlaybackState
{
	public string Area;

	public string Context;

	public string SelectedTitle;

	public string CurrentTitle;

	public int SelectedId;

	public int PreviewId;

	public int PlayingId;

	public int PendingId;

	public bool Active;

	public bool CanPreview;

	public bool Playing;

	public bool Muted;

	public double Seconds;

	public double Length;
}
