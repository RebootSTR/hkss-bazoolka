using UnityEngine;

namespace Bazoolka;

// Один штрих в плоскости выстрела. У него нет коллайдера и связи с Canvas.
internal static class AimGuide
{
    private const int Width = 288, Height = 16;
    private const float PixelsPerUnit = 112f;
    private const float MinMuzzleGap = 1f;
    // При полном отклонении середина нити описывает дугу радиусом около 9 единиц.
    private const float StickTravel = 6.25f;
    private static float MuzzleGap => MinMuzzleGap + AimInput.StickDeflection * StickTravel;

    private static Texture2D texture;
    private static Sprite sprite;
    private static SpriteRenderer stroke;
    private static float opacity;

    // Светлая нить с мягким тёмным краем, чтобы она читалась и на светлом фоне.
    // Текстура создаётся один раз, оба конца сходят на нет.
    private static Color32[] MakeStroke()
    {
        var pixels = new Color32[Width * Height];
        var ink = new Color(0.13f, 0.12f, 0.18f);
        var silk = new Color(1f, 0.97f, 0.88f);
        for (int x = 0; x < Width; x++)
        {
            float t = x / (Width - 1f);
            float taper = Mathf.SmoothStep(0f, 1f, t / 0.14f) * Mathf.SmoothStep(1f, 0f, (t - 0.25f) / 0.75f);
            float radius = 0.45f + 1.65f * taper;
            for (int y = 0; y < Height; y++)
            {
                float d = Mathf.Abs(y + 0.5f - Height / 2f) - radius;
                float core = Mathf.SmoothStep(1f, 0f, (d + 0.65f) / 1.3f);
                var color = Color.Lerp(ink, silk, core);
                color.a = taper * (core + (1f - core) * 0.46f * Mathf.SmoothStep(1f, 0f, d / 3f));
                pixels[y * Width + x] = color;
            }
        }
        return pixels;
    }

    private static void Create(HeroController hero)
    {
        texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        texture.SetPixels32(MakeStroke());
        texture.Apply(false, true);
        sprite = Sprite.Create(texture, new Rect(0, 0, Width, Height),
            new Vector2(0, 0.5f), PixelsPerUnit, 0, SpriteMeshType.FullRect);
        var obj = new GameObject("Bazoolka Aim") { layer = hero.gameObject.layer };
        stroke = obj.AddComponent<SpriteRenderer>();
        stroke.sprite = sprite;
        if (hero.TryGetComponent<Renderer>(out var body))
        {
            stroke.sortingLayerID = body.sortingLayerID;
            stroke.sortingOrder = body.sortingOrder + 1;
        }
    }

    private static float Fade(float current, bool firing, float seconds) =>
        Mathf.MoveTowards(current, firing ? 0.34f : 0.84f, 10f * seconds);

    internal static void Refresh(HeroController hero, Transform point, Vector2 direction, bool firing)
    {
        var gm = GameManager.UnsafeInstance;
        if (!point || !gm || !Application.isFocused || !hero.gameObject.activeInHierarchy ||
            !AimInput.InGameplay(gm, hero))
        {
            Hide();
            return;
        }

        if (!stroke)
        {
            Release();
            Create(hero);
        }

        // Мировые координаты исключают повторное отражение при развороте героя.
        var start = point.position + (Vector3)direction * MuzzleGap;
        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        stroke.transform.SetPositionAndRotation(start, Quaternion.AngleAxis(angle, Vector3.forward));
        opacity = Fade(opacity, firing, Time.deltaTime);
        stroke.color = new Color(1f, 1f, 1f, opacity);
        stroke.enabled = true;
    }

    internal static void Hide()
    {
        if (stroke) stroke.enabled = false;
        opacity = 0f;
    }

    internal static void Release()
    {
        if (stroke) Object.Destroy(stroke.gameObject);
        if (sprite) Object.Destroy(sprite);
        if (texture) Object.Destroy(texture);
        stroke = null;
        sprite = null;
        texture = null;
        opacity = 0f;
    }
}
