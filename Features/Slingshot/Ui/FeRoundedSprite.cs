// 移植自 FractionateEverything（MIT License）
//   上游文件：FractionateEverything/src/UI/MainPanel/Theme/RoundedSpriteFactory.cs
//   上游仓库：https://github.com/MengLeiFudge/MLJ_DSPmods
//   Copyright (c) 2025 MengLeiFudge
// 移植范围：运行时程序化生成圆角九宫格 Sprite（填充 + 1px 描边环），不引入任何美术资源。
// 两张 Sprite 均为 Sliced 模式，任意尺寸拉伸不变形；配合 Image.color 作为卡片/按钮/下拉底板。
using UnityEngine;

namespace DSPMechDawn.Features.Slingshot.Ui
{
    /// <summary>
    /// 运行时程序化圆角九宫格 Sprite 工厂（Fill = 圆角实心；Border = 1px 描边环）。
    /// </summary>
    internal static class FeRoundedSprite
    {
        private const int Radius = 8;
        private const int Size = Radius * 2 + 1;

        private static Sprite _fillSprite;
        private static Sprite _borderSprite;

        internal static Sprite GetFillSprite()
        {
            if (_fillSprite == null)
            {
                _fillSprite = BuildFill();
            }
            return _fillSprite;
        }

        internal static Sprite GetBorderSprite()
        {
            if (_borderSprite == null)
            {
                _borderSprite = BuildBorder();
            }
            return _borderSprite;
        }

        private static Sprite BuildFill()
        {
            Texture2D texture = NewTexture();
            Color solid = Color.white;
            Color clear = new Color(1f, 1f, 1f, 0f);
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    texture.SetPixel(x, y, IsInsideRoundedRect(x, y, 0f) ? solid : clear);
                }
            }
            texture.Apply();
            return CreateSlicedSprite(texture);
        }

        private static Sprite BuildBorder()
        {
            Texture2D texture = NewTexture();
            Color solid = Color.white;
            Color clear = new Color(1f, 1f, 1f, 0f);
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    bool outside = !IsInsideRoundedRect(x, y, 0f);
                    bool inside = IsInsideRoundedRect(x, y, 1f);
                    texture.SetPixel(x, y, outside || inside ? clear : solid);
                }
            }
            texture.Apply();
            return CreateSlicedSprite(texture);
        }

        private static Texture2D NewTexture()
        {
            return new Texture2D(Size, Size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "MechDawn-RoundedSprite",
            };
        }

        private static Sprite CreateSlicedSprite(Texture2D texture)
        {
            Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, Size, Size), new Vector2(0.5f, 0.5f), 100f, 0u,
                SpriteMeshType.FullRect, new Vector4(Radius, Radius, Radius, Radius));
            sprite.name = "MechDawn-Rounded";
            Object.DontDestroyOnLoad(texture);
            Object.DontDestroyOnLoad(sprite);
            return sprite;
        }

        /// <summary>以 <paramref name="inset"/> 像素向内收缩后，判断点 (x+0.5, y+0.5) 是否在圆角矩形内。</summary>
        private static bool IsInsideRoundedRect(int x, int y, float inset)
        {
            float px = x + 0.5f;
            float py = y + 0.5f;
            float left = inset;
            float right = Size - inset;
            float bottom = inset;
            float top = Size - inset;
            if (px < left || px > right || py < bottom || py > top)
            {
                return false;
            }
            float radius = Radius - inset;
            if (radius <= 0f)
            {
                return true;
            }
            float cx = px < left + radius ? left + radius : (px > right - radius ? right - radius : px);
            float cy = py < bottom + radius ? bottom + radius : (py > top - radius ? top - radius : py);
            float dx = px - cx;
            float dy = py - cy;
            return dx * dx + dy * dy <= radius * radius;
        }
    }
}
