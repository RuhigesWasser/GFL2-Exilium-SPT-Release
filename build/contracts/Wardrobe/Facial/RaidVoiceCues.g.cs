namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        enum DirectionKey : byte
        {
            None, Open, Half, Closed, Host, Kuro, Drowsy, Rim, Bright, Freeze, Food, Spoken
        }

        static DirectionKey ReadLine(string path, out string actor, out NativeFaceTake face)
            => throw new System.NotSupportedException();
    }
}
