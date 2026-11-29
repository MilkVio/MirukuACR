using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Utility;
using ECommons.DalamudServices;

namespace MilkVio.Common;

internal sealed class PositionalColors
{
    private const float MinThickness = 0.5f;
    private const float MaxThickness = 8f;
    private const float DefaultRingThickness = 1.5f;
    private const float DefaultSectorThickness = 2f;

    private sealed class Palette
    {
        public Vector3 Correct = new(0.400f, 0.733f, 0.416f);
        public Vector3 Wrong = new(0.898f, 0.451f, 0.451f);
        public float Saturation = 1f;
        public float RingThickness = DefaultRingThickness;
        public float SectorThickness = DefaultSectorThickness;
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { IncludeFields = true, WriteIndented = true };
    private static string SettingsPath => Path.Combine(Svc.PluginInterface.ConfigDirectory.FullName,
        "ACRAuthorSettings", "MilkVio", "PositionalColors.json");
    public static PositionalColors Instance { get; } = new();

    private Palette _palette = Load();
    private bool _dirty;
    private bool _saveFailed;

    public float RingThickness => _palette.RingThickness;
    public float SectorThickness => _palette.SectorThickness;

    public (uint Fill, uint Edge) Get(bool correct)
    {
        var color = correct ? _palette.Correct : _palette.Wrong;
        var gray = new Vector3(color.X * 0.299f + color.Y * 0.587f + color.Z * 0.114f);
        var fill = Vector3.Clamp(gray + (color - gray) * _palette.Saturation, Vector3.Zero, Vector3.One);
        return (Pack(fill, 80), Pack(Vector3.Lerp(fill, Vector3.One, 0.18f), 170));
    }

    private static uint Pack(Vector3 rgb, uint alpha)
        => (uint)(rgb.X * 255f + 0.5f) | ((uint)(rgb.Y * 255f + 0.5f) << 8)
            | ((uint)(rgb.Z * 255f + 0.5f) << 16) | (alpha << 24);

    public void DrawSettings()
    {
        ImGui.Separator();
        ImGui.TextUnformatted("身位指示器外观");
        _dirty |= ImGui.ColorEdit3("站对颜色", ref _palette.Correct);
        _dirty |= ImGui.ColorEdit3("站反颜色", ref _palette.Wrong);
        _dirty |= ImGui.SliderFloat("身位饱和度", ref _palette.Saturation, 0f, 2f, "%.2f", ImGuiSliderFlags.AlwaysClamp);
        _dirty |= ImGui.SliderFloat("目标圈线宽", ref _palette.RingThickness, MinThickness, MaxThickness, "%.1f px", ImGuiSliderFlags.AlwaysClamp);
        _dirty |= ImGui.SliderFloat("身位扇区线宽", ref _palette.SectorThickness, MinThickness, MaxThickness, "%.1f px", ImGuiSliderFlags.AlwaysClamp);
        if (ImGui.Button("恢复默认外观"))
        {
            _palette = new Palette();
            _dirty = true;
        }
        if (_dirty && !ImGui.IsAnyItemActive())
        {
            _dirty = false;
            try
            {
                var path = SettingsPath;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                FilesystemUtil.WriteAllTextSafe(path, JsonSerializer.Serialize(_palette, JsonOptions));
                _saveFailed = false;
            }
            catch (Exception)
            {
                _saveFailed = true;
            }
        }
        if (_saveFailed)
            ImGui.TextDisabled("身位指示器外观未能保存，当前设置将在本次使用期间生效。");
    }

    private static Palette Load()
    {
        try
        {
            var path = SettingsPath;
            if (File.Exists(path) && JsonSerializer.Deserialize<Palette>(File.ReadAllText(path), JsonOptions) is { } palette
                && float.IsFinite(palette.Saturation) && IsFinite(palette.Correct) && IsFinite(palette.Wrong))
            {
                palette.Correct = Vector3.Clamp(palette.Correct, Vector3.Zero, Vector3.One);
                palette.Wrong = Vector3.Clamp(palette.Wrong, Vector3.Zero, Vector3.One);
                palette.Saturation = Math.Clamp(palette.Saturation, 0f, 2f);
                palette.RingThickness = ClampThickness(palette.RingThickness, DefaultRingThickness);
                palette.SectorThickness = ClampThickness(palette.SectorThickness, DefaultSectorThickness);
                return palette;
            }
        }
        catch (Exception) { }
        return new Palette();
    }

    private static bool IsFinite(Vector3 color)
        => float.IsFinite(color.X) && float.IsFinite(color.Y) && float.IsFinite(color.Z);

    private static float ClampThickness(float value, float fallback)
        => float.IsFinite(value) ? Math.Clamp(value, MinThickness, MaxThickness) : fallback;
}
