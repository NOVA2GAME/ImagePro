namespace Nova.IMGPro
{
    public enum DrawShape
    {
        None = 0,
        Circle = 1,
        Rectangle = 2,
        Hexagon = 3
    }

    public enum GradientType
    {
        Linear,
        Corner,
        Radial
    }

    public enum MaterialMode
    {
        Dynamic,
        Shared
    }

    internal enum CornerStyleType
    {
        Sharp, Rounded, Cropped, BoxCut, CircleCut
    }
}
