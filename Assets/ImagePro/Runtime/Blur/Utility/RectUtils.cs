using UnityEngine;

namespace Nova.IMGPro
{
    internal static class RectUtils
    {
        internal static Rect Intersect(Rect a, Rect b)
        {
            float xMin = Mathf.Max(a.xMin, b.xMin);
            float xMax = Mathf.Min(a.xMax, b.xMax);
            float yMin = Mathf.Max(a.yMin, b.yMin);
            float yMax = Mathf.Min(a.yMax, b.yMax);

            if (xMin < xMax && yMin < yMax)
            {
                return new Rect(xMin, yMin, xMax - xMin, yMax - yMin);
            }

            return Rect.zero;
        }
    }
}
