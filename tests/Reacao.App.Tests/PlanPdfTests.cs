using Avalonia;
using Avalonia.Headless.XUnit;
using Reacao.App.Localization;
using Reacao.App.Services;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.Editor.Assistant;
using UglyToad.PdfPig;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Plantas em PDF: uma folha por nível, em escala, com os nomes e as cargas em texto.</summary>
public sealed class PlanPdfTests
{
    [Fact]
    public void Sheet_is_the_smallest_that_takes_the_model_at_1_to_50()
    {
        Assert.Equal(("A3", 420.0, 50), Pick(12, 9));   // 240 × 180 mm de desenho
        Assert.Equal(("A3", 297.0, 50), Pick(9, 15));   // em pé
        Assert.Equal(("A2", 594.0, 50), Pick(25, 12));  // 500 mm não cabe no A3
        Assert.Equal(("A1", 841.0, 50), Pick(35, 20));
        Assert.Equal(("A1", 841.0, 75), Pick(50, 30));  // 1.000 mm não cabe no A1 a 1:50
        static (string, double, int) Pick(double w, double h) => (PlanPdf.Fit(w, h).Name, PlanPdf.Fit(w, h).Width, PlanPdf.Fit(w, h).Scale);
    }

    [AvaloniaFact]
    public async Task Each_level_goes_to_a_sheet_in_scale_with_names_and_loads()
    {
        var dir = Directory.CreateTempSubdirectory("reacao-planta-").FullName;
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        vm.Registry.Run("file.new");
        var path = Path.Combine(dir, "plantas.pdf");
        await vm.ExportPlansAsync(path);
        Assert.False(File.Exists(path)); // modelo vazio: recado, sem arquivo
        Assert.Equal(Localizer.Instance["planPdf.none"], vm.Message);

        AddMemberOp Beam(double x1, double y1, double x2, double y2, double z) => new(x1, y1, z, x2, y2, z, "Ret 15x40", "C25", Funcao: "viga");
        var ops = new List<ProposalOperation>();
        foreach (var (x, y) in new[] { (0, 0), (6, 0), (6, 4), (0, 4) })
            ops.Add(new AddMemberOp(x, y, 0, x, y, 6, "Ret 20x30", "C25", Funcao: "pilar"));
        foreach (var z in new[] { 3.0, 6.0 })
        {
            ops.AddRange([Beam(0, 0, 6, 0, z), Beam(6, 0, 6, 4, z), Beam(6, 4, 0, 4, z), Beam(0, 4, 0, 0, z)]);
            ops.Add(new PlateOp([[0, 0, z], [6, 0, z], [6, 4, z], [0, 4, z]], 0.12, "C25"));
        }

        Assert.True(vm.Assistant.Approve(vm.Assistant.Submit("teste", "modelo", ops).Id, [.. Enumerable.Range(0, ops.Count)]));
        await vm.ExportPlansAsync(path);
        Assert.Equal(Localizer.Instance.Format("planPdf.done", "plantas.pdf", 3, "A3", 50), vm.Message);

        using var pdf = PdfDocument.Open(path);
        Assert.Equal(3, pdf.NumberOfPages); // a base, só com os pilares, e os dois pisos
        foreach (var page in pdf.GetPages())
        {
            Assert.Equal(420 * 72 / 25.4, page.Width, 1.0);
            Assert.Contains("1:50", page.Text, StringComparison.Ordinal);
            Assert.Equal(page.Number > 1, page.Text.Contains("maci", StringComparison.Ordinal)); // nome do tipo da laje
            // Nomes dos quatro pilares, todos no mesmo canto: 6 m a 1:50 são 120 mm entre eles.
            var x = Enumerable.Range(0, page.Letters.Count - 1).Where(i => page.Letters[i].Value == "P" && char.IsDigit(page.Letters[i + 1].Value[0]))
                .Select(i => page.Letters[i].StartBaseLine.X * 25.4 / 72).ToList();
            Assert.Equal(4, x.Count);
            Assert.Equal(120, x.Max() - x.Min(), 0.2);
            // Modelo no meio dos 420 mm: o eixo dos pilares da esquerda a 150, e o nome logo à direita da face deles.
            Assert.InRange(x.Min(), 150, 156);
        }
    }
}
