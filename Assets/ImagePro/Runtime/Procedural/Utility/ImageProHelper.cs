using UnityEngine;
using UnityEngine.UI;

namespace Nova.IMGPro
{
    internal static class ImageProHelper
    {
        static readonly Vector3[] xyBuffer = new Vector3[4];
        static readonly Vector3[] uvBuffer = new Vector3[4];

        internal static void GenerateSimpleSprite(VertexHelper vh, bool preserveAspect, Canvas canvas,
            RectTransform rectTransform, Sprite activeSprite, Color32 color)
        {
            vh.Clear();

            Vector4 dimensions = GetDrawingDimensions(preserveAspect, activeSprite, canvas, rectTransform);
            Vector4 uv = activeSprite != null
                ? UnityEngine.Sprites.DataUtility.GetOuterUV(activeSprite)
                : new Vector4(0, 0, 1, 1);
            Vector2 size = new(dimensions.z - dimensions.x, dimensions.w - dimensions.y);

            vh.AddVert(new Vector3(dimensions.x, dimensions.y), color, new Vector2(uv.x, uv.y),
                Vector2.zero, size, Vector2.zero, Vector3.zero, Vector4.zero);
            vh.AddVert(new Vector3(dimensions.x, dimensions.w), color, new Vector2(uv.x, uv.w),
                Vector2.up, size, Vector2.zero, Vector3.zero, Vector4.zero);
            vh.AddVert(new Vector3(dimensions.z, dimensions.w), color, new Vector2(uv.z, uv.w),
                Vector2.one, size, Vector2.zero, Vector3.zero, Vector4.zero);
            vh.AddVert(new Vector3(dimensions.z, dimensions.y), color, new Vector2(uv.z, uv.y),
                Vector2.right, size, Vector2.zero, Vector3.zero, Vector4.zero);
            vh.AddTriangle(0, 1, 2);
            vh.AddTriangle(2, 3, 0);
        }

        internal static void GenerateFilledSprite(VertexHelper toFill, bool preserveAspect, Canvas canvas,
            RectTransform rectTransform, Sprite activeSprite, Color32 color, Image.FillMethod fillMethod,
            float fillAmount, int fillOrigin, bool fillClockwise)
        {
            toFill.Clear();

            if (fillAmount < 0.001f)
            {
                return;
            }

            Vector4 v = GetDrawingDimensions(preserveAspect, activeSprite, canvas, rectTransform);
            Vector2 size = new(v.z - v.x, v.w - v.y);
            Vector2 origin = new(v.x, v.y);

            Vector4 outer = activeSprite != null
                ? UnityEngine.Sprites.DataUtility.GetOuterUV(activeSprite)
                : new Vector4(0, 0, 1, 1);

            float tx0 = outer.x;
            float ty0 = outer.y;
            float tx1 = outer.z;
            float ty1 = outer.w;

            // 水平和垂直填充只需要提前截断矩形和 UV。
            if (fillMethod == Image.FillMethod.Horizontal || fillMethod == Image.FillMethod.Vertical)
            {
                if (fillMethod == Image.FillMethod.Horizontal)
                {
                    float fill = (tx1 - tx0) * fillAmount;

                    if (fillOrigin == 1)
                    {
                        v.x = v.z - (v.z - v.x) * fillAmount;
                        tx0 = tx1 - fill;
                    }
                    else
                    {
                        v.z = v.x + (v.z - v.x) * fillAmount;
                        tx1 = tx0 + fill;
                    }
                }
                else if (fillMethod == Image.FillMethod.Vertical)
                {
                    float fill = (ty1 - ty0) * fillAmount;

                    if (fillOrigin == 1)
                    {
                        v.y = v.w - (v.w - v.y) * fillAmount;
                        ty0 = ty1 - fill;
                    }
                    else
                    {
                        v.w = v.y + (v.w - v.y) * fillAmount;
                        ty1 = ty0 + fill;
                    }
                }
            }

            xyBuffer[0] = new Vector2(v.x, v.y);
            xyBuffer[1] = new Vector2(v.x, v.w);
            xyBuffer[2] = new Vector2(v.z, v.w);
            xyBuffer[3] = new Vector2(v.z, v.y);

            uvBuffer[0] = new Vector2(tx0, ty0);
            uvBuffer[1] = new Vector2(tx0, ty1);
            uvBuffer[2] = new Vector2(tx1, ty1);
            uvBuffer[3] = new Vector2(tx1, ty0);

            // 径向填充按 90/180/360 度拆成扇区，位置与贴图 UV 使用相同边界裁剪。
            if (fillAmount < 1f && fillMethod != Image.FillMethod.Horizontal &&
                fillMethod != Image.FillMethod.Vertical)
            {
                if (fillMethod == Image.FillMethod.Radial90)
                {
                    if (RadialCut(xyBuffer, uvBuffer, fillAmount, fillClockwise, fillOrigin))
                    {
                        AddQuad(toFill, xyBuffer, color, uvBuffer, origin, size);
                    }
                }
                else if (fillMethod == Image.FillMethod.Radial180)
                {
                    for (int side = 0; side < 2; ++side)
                    {
                        float fx0, fx1, fy0, fy1;
                        int even = fillOrigin > 1 ? 1 : 0;

                        if (fillOrigin == 0 || fillOrigin == 2)
                        {
                            fy0 = 0f;
                            fy1 = 1f;
                            if (side == even)
                            {
                                fx0 = 0f;
                                fx1 = 0.5f;
                            }
                            else
                            {
                                fx0 = 0.5f;
                                fx1 = 1f;
                            }
                        }
                        else
                        {
                            fx0 = 0f;
                            fx1 = 1f;
                            if (side == even)
                            {
                                fy0 = 0.5f;
                                fy1 = 1f;
                            }
                            else
                            {
                                fy0 = 0f;
                                fy1 = 0.5f;
                            }
                        }

                        xyBuffer[0].x = Mathf.Lerp(v.x, v.z, fx0);
                        xyBuffer[1].x = xyBuffer[0].x;
                        xyBuffer[2].x = Mathf.Lerp(v.x, v.z, fx1);
                        xyBuffer[3].x = xyBuffer[2].x;

                        xyBuffer[0].y = Mathf.Lerp(v.y, v.w, fy0);
                        xyBuffer[1].y = Mathf.Lerp(v.y, v.w, fy1);
                        xyBuffer[2].y = xyBuffer[1].y;
                        xyBuffer[3].y = xyBuffer[0].y;

                        uvBuffer[0].x = Mathf.Lerp(tx0, tx1, fx0);
                        uvBuffer[1].x = uvBuffer[0].x;
                        uvBuffer[2].x = Mathf.Lerp(tx0, tx1, fx1);
                        uvBuffer[3].x = uvBuffer[2].x;

                        uvBuffer[0].y = Mathf.Lerp(ty0, ty1, fy0);
                        uvBuffer[1].y = Mathf.Lerp(ty0, ty1, fy1);
                        uvBuffer[2].y = uvBuffer[1].y;
                        uvBuffer[3].y = uvBuffer[0].y;

                        float val = fillClockwise ? fillAmount * 2f - side : fillAmount * 2f - (1 - side);

                        if (RadialCut(xyBuffer, uvBuffer, Mathf.Clamp01(val), fillClockwise, (side + fillOrigin + 3) % 4))
                        {
                            AddQuad(toFill, xyBuffer, color, uvBuffer, origin, size);
                        }
                    }
                }
                else if (fillMethod == Image.FillMethod.Radial360)
                {
                    for (int corner = 0; corner < 4; ++corner)
                    {
                        float fx0, fx1, fy0, fy1;

                        if (corner < 2)
                        {
                            fx0 = 0f;
                            fx1 = 0.5f;
                        }
                        else
                        {
                            fx0 = 0.5f;
                            fx1 = 1f;
                        }

                        if (corner == 0 || corner == 3)
                        {
                            fy0 = 0f;
                            fy1 = 0.5f;
                        }
                        else
                        {
                            fy0 = 0.5f;
                            fy1 = 1f;
                        }

                        xyBuffer[0].x = Mathf.Lerp(v.x, v.z, fx0);
                        xyBuffer[1].x = xyBuffer[0].x;
                        xyBuffer[2].x = Mathf.Lerp(v.x, v.z, fx1);
                        xyBuffer[3].x = xyBuffer[2].x;

                        xyBuffer[0].y = Mathf.Lerp(v.y, v.w, fy0);
                        xyBuffer[1].y = Mathf.Lerp(v.y, v.w, fy1);
                        xyBuffer[2].y = xyBuffer[1].y;
                        xyBuffer[3].y = xyBuffer[0].y;

                        uvBuffer[0].x = Mathf.Lerp(tx0, tx1, fx0);
                        uvBuffer[1].x = uvBuffer[0].x;
                        uvBuffer[2].x = Mathf.Lerp(tx0, tx1, fx1);
                        uvBuffer[3].x = uvBuffer[2].x;

                        uvBuffer[0].y = Mathf.Lerp(ty0, ty1, fy0);
                        uvBuffer[1].y = Mathf.Lerp(ty0, ty1, fy1);
                        uvBuffer[2].y = uvBuffer[1].y;
                        uvBuffer[3].y = uvBuffer[0].y;

                        float val = fillClockwise
                            ? fillAmount * 4f - ((corner + fillOrigin) % 4)
                            : fillAmount * 4f - (3 - ((corner + fillOrigin) % 4));

                        if (RadialCut(xyBuffer, uvBuffer, Mathf.Clamp01(val), fillClockwise, (corner + 2) % 4))
                        {
                            AddQuad(toFill, xyBuffer, color, uvBuffer, origin, size);
                        }
                    }
                }
            }
            else
            {
                AddQuad(toFill, xyBuffer, color, uvBuffer, origin, size);
            }
        }

        static void AddQuad(VertexHelper vertexHelper, Vector3[] quadPositions, Color32 color,
            Vector3[] quadUVs, Vector2 origin, Vector2 size)
        {
            int startIndex = vertexHelper.currentVertCount;

            for (int i = 0; i < 4; ++i)
            {
                // UV0 采样图集。UV1 按裁切前的完整绘制区域归一化，填充只裁掉形状，不能拉伸渐变。
                Vector2 local = (Vector2)quadPositions[i] - origin;
                Vector2 shapeUV = new(size.x == 0 ? 0 : local.x / size.x, size.y == 0 ? 0 : local.y / size.y);
                vertexHelper.AddVert(quadPositions[i], color, quadUVs[i], shapeUV, size, Vector2.zero,
                    Vector3.zero, Vector4.zero);
            }

            vertexHelper.AddTriangle(startIndex, startIndex + 1, startIndex + 2);
            vertexHelper.AddTriangle(startIndex + 2, startIndex + 3, startIndex);
        }

        static Vector4 GetDrawingDimensions(bool shouldPreserveAspect, Sprite activeSprite, Canvas canvas,
            RectTransform rectTransform)
        {
            Rect r = GetPixelAdjustedRect(canvas, rectTransform);
            // 无图片时使用完整矩形，亚像素尺寸和零尺寸不参与像素取整及除法。
            if (activeSprite == null)
                return new Vector4(r.x, r.y, r.xMax, r.yMax);

            Vector4 padding = UnityEngine.Sprites.DataUtility.GetPadding(activeSprite);
            Vector2 size = activeSprite.rect.size;
            int spriteW = Mathf.Max(1, Mathf.RoundToInt(size.x));
            int spriteH = Mathf.Max(1, Mathf.RoundToInt(size.y));

            Vector4 v = new Vector4(
                padding.x / spriteW,
                padding.y / spriteH,
                (spriteW - padding.z) / spriteW,
                (spriteH - padding.w) / spriteH);

            if (shouldPreserveAspect && size.sqrMagnitude > 0.0f)
            {
                PreserveSpriteAspectRatio(ref r, rectTransform, size);
            }

            v = new Vector4(
                r.x + r.width * v.x,
                r.y + r.height * v.y,
                r.x + r.width * v.z,
                r.y + r.height * v.w
            );

            return v;
        }

        internal static void PreserveSpriteAspectRatio(ref Rect rect, RectTransform rectTransform, Vector2 spriteSize)
        {
            float spriteRatio = spriteSize.x / spriteSize.y;
            float rectRatio = rect.width / rect.height;

            if (spriteRatio > rectRatio)
            {
                float oldHeight = rect.height;
                rect.height = rect.width * (1.0f / spriteRatio);
                rect.y += (oldHeight - rect.height) * rectTransform.pivot.y;
            }
            else
            {
                float oldWidth = rect.width;
                rect.width = rect.height * spriteRatio;
                rect.x += (oldWidth - rect.width) * rectTransform.pivot.x;
            }
        }

        static Rect GetPixelAdjustedRect(Canvas canvas, RectTransform rectTransform)
        {
            if (!canvas || canvas.renderMode == RenderMode.WorldSpace || canvas.scaleFactor == 0.0f ||
                !canvas.pixelPerfect)
            {
                return rectTransform.rect;
            }

            return RectTransformUtility.PixelAdjustRect(rectTransform, canvas);
        }

        static bool RadialCut(Vector3[] xy, Vector3[] uv, float fill, bool invert, int corner)
        {
            // 没有可填充区域。
            if (fill < 0.001f) return false;

            // 奇数象限需要反转填充方向。
            if ((corner & 1) == 1) invert = !invert;

            // 已完整填充，无需裁剪。
            if (!invert && fill > 0.999f) return true;

            // 将 0-1 的填充值转换为 0-90 度的弧度角。
            float angle = Mathf.Clamp01(fill);
            if (invert) angle = 1f - angle;
            angle *= 90f * Mathf.Deg2Rad;

            // 计算裁剪边界在 X/Y 方向上的投影比例。
            float cos = Mathf.Cos(angle);
            float sin = Mathf.Sin(angle);

            RadialCut(xy, cos, sin, invert, corner);
            RadialCut(uv, cos, sin, invert, corner);
            return true;
        }

        static void RadialCut(Vector3[] xy, float cos, float sin, bool invert, int corner)
        {
            int i0 = corner;
            int i1 = ((corner + 1) % 4);
            int i2 = ((corner + 2) % 4);
            int i3 = ((corner + 3) % 4);

            if ((corner & 1) == 1)
            {
                if (sin > cos)
                {
                    cos /= sin;
                    sin = 1f;

                    if (invert)
                    {
                        xy[i1].x = Mathf.Lerp(xy[i0].x, xy[i2].x, cos);
                        xy[i2].x = xy[i1].x;
                    }
                }
                else if (cos > sin)
                {
                    sin /= cos;
                    cos = 1f;

                    if (!invert)
                    {
                        xy[i2].y = Mathf.Lerp(xy[i0].y, xy[i2].y, sin);
                        xy[i3].y = xy[i2].y;
                    }
                }
                else
                {
                    cos = 1f;
                    sin = 1f;
                }

                if (!invert) xy[i3].x = Mathf.Lerp(xy[i0].x, xy[i2].x, cos);
                else xy[i1].y = Mathf.Lerp(xy[i0].y, xy[i2].y, sin);
            }
            else
            {
                if (cos > sin)
                {
                    sin /= cos;
                    cos = 1f;

                    if (!invert)
                    {
                        xy[i1].y = Mathf.Lerp(xy[i0].y, xy[i2].y, sin);
                        xy[i2].y = xy[i1].y;
                    }
                }
                else if (sin > cos)
                {
                    cos /= sin;
                    sin = 1f;

                    if (invert)
                    {
                        xy[i2].x = Mathf.Lerp(xy[i0].x, xy[i2].x, cos);
                        xy[i3].x = xy[i2].x;
                    }
                }
                else
                {
                    cos = 1f;
                    sin = 1f;
                }

                if (invert) xy[i3].y = Mathf.Lerp(xy[i0].y, xy[i2].y, sin);
                else xy[i1].x = Mathf.Lerp(xy[i0].x, xy[i2].x, cos);
            }
        }
    }
}
