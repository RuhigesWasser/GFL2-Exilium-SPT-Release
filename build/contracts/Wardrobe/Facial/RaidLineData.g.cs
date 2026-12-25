namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        enum LineTone : byte
        {
            None, Focus, Resolve, Sharp, Alert, Startle, Doubt, Concern,
            Relief, Smile, Bright, Shy, Play, Proud
        }

        static readonly string[] LineTags;
        static string LineSheet(string character) => throw new System.NotSupportedException();
    }
}
