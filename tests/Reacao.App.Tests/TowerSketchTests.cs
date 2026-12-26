using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Reacao.App.Views.Controls;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Prévia da torre no gerador (pedido do coordenador, 26/12): elevação ao longo de Y com a face da frente cheia e as de
// trás tracejadas, para o X das diagonais não se embaralhar com o da face oposta.
public sealed class TowerSketchTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [AvaloniaFact]
    public void Tower_preview_draws_the_front_face_solid()
    {
        _s.Vm.Registry.Run("file.new");
        _s.Vm.Registry.Run("model.generators");
        var g = _s.Vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "tower");

        // Quadrada em K (padrão): a face da frente (y mínimo) tem 2 montantes, 2 trechos de horizontal e 2 diagonais por painel.
        var front = g.Lines.Where(FrameSketch.IsFront(g)).ToList();
        Assert.Equal(6 * 6, front.Count);
        Assert.All(front, l => Assert.True(l.Start.Y < 0 && l.End.Y < 0));

        foreach (var (bracing, name, sides) in new[] { (TowerBracing.X, "x", "4"), (TowerBracing.K, "k", "4"), (TowerBracing.Single, "triangular", "3") })
        {
            g.TowerSidesText = sides;
            g.Bracing = g.Bracings.Single(b => (TowerBracing)b.Value == bracing);
            Assert.True(g.CanGenerate);
            // Triangular simples: 2 montantes, 1 horizontal e 1 diagonal por painel na face de frente (inclinada em planta).
            if (sides == "3")
                Assert.Equal(6 * 4, g.Lines.Count(FrameSketch.IsFront(g)));
            var w = new Window { Width = 520, Height = 640, Content = new FrameSketch { Model = g } };
            w.Show();
            var shots = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
            if (!string.IsNullOrEmpty(shots) && w.CaptureRenderedFrame() is { } frame)
            {
                Directory.CreateDirectory(shots);
                frame.Save(Path.Combine(shots, $"gerador-torre-{name}.png"), new PngBitmapEncoderOptions());
            }

            w.Close();
        }
    }
}
