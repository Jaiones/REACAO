using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Memorial;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Memorial e apostila (10.2b): a tela verifica aço e concreto com os resultados do último cálculo e grava o HTML da
// ApostilaDocument; no nível apostila entra a barra de exemplo da análise. Viga de aço W 460 x 52,0 e viga de concreto
// 20 × 50 biapoiadas de 6 m com 20 kN/m (Martha, Análise de Estruturas, 2. ed., 2017, cap. 3).
public sealed class MemorialScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Beams()
    {
        var profile = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p : throw new InvalidOperationException();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 0, 5, 0);
        m.AddNode(4, 6, 5, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam, LateralBuckling = new() { Top = new() { UnbracedLength = 1.5 }, Bottom = new() { UnbracedLength = 1.5 } } },
        });
        m.AddMember(new Member(2, m.GetNode(3), m.GetNode(4), new RectangleSection(0.20, 0.50).ToCoreSection(),
            Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Beam } });
        foreach (var (a, b) in new[] { (1, 2), (3, 4) })
        {
            m.AddSupport(new Support(m.GetNode(a), [true, true, true, true, false, false]));
            m.AddSupport(new Support(m.GetNode(b), [false, true, true, true, false, false]));
        }

        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -20));
        q.Add(new MemberUniformLoad(m.GetMember(2), LoadDirection.GlobalZ, -20));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        return ModelFile.ToJson(m);
    }

    [Fact]
    public async Task Generates_the_html_with_steel_and_concrete_and_the_example_member()
    {
        _s.Vm.Session.OpenJson(Beams());
        Assert.True(_s.Vm.Registry.Run("report.memorial"));
        var vm = _s.Vm.Memorial!;
        Assert.Null(await vm.BuildAsync());
        Assert.Equal("Calcule o modelo antes de gerar o memorial.", vm.Message);

        _s.Vm.RunAnalysisNow();
        vm.Level = vm.Levels.Single(l => l.Value == ApostilaLevel.Tutorial);
        var doc = (await vm.BuildAsync())!;
        Assert.Equal(ApostilaLevel.Tutorial, doc.Level);
        Assert.Equal(2, doc.Elements.Count);
        Assert.Contains(doc.Elements, e => e.Code == "ABNT NBR 8800");
        Assert.Contains(doc.Elements, e => e.Checks.Any(c => c.Id == "FLEXAO"));
        Assert.NotNull(doc.Analysis); // sem número escolhido: a barra de maior aproveitamento
        vm.ExampleMember = "2";
        Assert.Equal(2, (await vm.BuildAsync())!.Analysis!.MemberId);

        var path = Path.Combine(Path.GetTempPath(), $"memorial-{Guid.NewGuid():N}.html");
        string? opened = null;
        var model = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
        var screen = new Reacao.App.ViewModels.Panes.MemorialViewModel(_s.L)
        {
            Source = () => (_s.Vm.ResultsView.Set, model),
            PickPath = _ => Task.FromResult<string?>(path),
            OpenFile = p => opened = p,
        };
        await screen.GenerateCommand.ExecuteAsync(null);
        try
        {
            Assert.Equal(path, opened);
            Assert.Contains("<html", File.ReadAllText(path));
            Assert.Equal($"Memorial gravado em {path} (2 barra(s)).", screen.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
