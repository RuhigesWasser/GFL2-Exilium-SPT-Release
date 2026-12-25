namespace Gfl2.Destroyer;

internal static partial class VoiceArchiveSupplement
{
	internal readonly struct Take
	{
		internal readonly string File;

		internal readonly string Title;

		internal readonly string Caption;

		internal readonly string RadioSpeaker;

		internal Take(string file, string title, string caption, string radioSpeaker = null)
		{
			File = file;
			Title = title;
			Caption = caption;
			RadioSpeaker = radioSpeaker;
		}
	}
}
