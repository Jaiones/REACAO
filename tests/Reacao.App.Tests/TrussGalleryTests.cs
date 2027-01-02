using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Treliça plana da galeria do começo ao fim (fila do coordenador, 26/12): gerar com os valores da tela, pôr no banzo superior
// as cargas de uma cobertura espaçada de 5 m (0,30 kN/m² de telha e terças no peso próprio e 0,25 kN/m² de sobrecarga, NBR
// 8800:2024, B.5.1), calcular com as combinações que o programa gera, verificar as barras, gerar as ligações e verificá-las,
// sem nada reprovado. Também toda em tubo (banzos e diagonais circulares), com os nós soldados verificados.
public sealed class TrussGalleryTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Theory]
    [InlineData(null, null)]
    [InlineData("Tubo Ø 114,30 x 4,75", "Tubo Ø 60,30 x 3,00")]
    public async Task Truss_with_gallery_defaults_passes_members_and_connections(string? chord, string? web)
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "truss");
        Section Pick(string name)
        {
            var s = ProfileCatalogs.FindAll(name).First(p => p.Designation == name).ToCoreSection();
            g.Sections.Add(s);
            return s;
        }

        if (chord is not null)
        {
            (g.BeamSection, g.BraceSection) = (Pick(chord), Pick(web!));
            // Na triangular da galeria as diagonais chegam ao banzo a 15° (fora da tabela 7.2 da NBR 16239): a tela avisa, e com
            // banzos paralelos o aviso some.
            Assert.Contains("chega ao banzo a 15°", g.Summary);
            g.TrussEndText = "2";
            Assert.DoesNotContain("chega ao banzo", g.Summary);
        }
        Assert.True(g.Generate(), g.Summary);

        // Cargas no banzo superior, nos casos que o programa já traz.
        var d = vm.Session.Document;
        var top = d.Members.Values.Where(m => m.Design?.Role == MemberRole.Beam && (m.Start.Z > 1e-6 || m.End.Z > 1e-6)).Select(m => m.Id).ToList();
        Assert.NotEmpty(top);
        vm.Session.History.Execute(DrawEdits.AddMemberLoads(d.LoadCases[0].Key, top, LoadDirection.GlobalZ, -0.30 * 5));
        vm.Session.History.Execute(DrawEdits.AddMemberLoads(d.LoadCases[1].Key, top, LoadDirection.GlobalZ, -0.25 * 5));
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults, vm.Message);

        await vm.OpenMemberChecksAsync();
        var rows = vm.MemberChecks!.Rows;
        Assert.NotEmpty(rows);
        var failing = rows.Where(r => r.Result.Status != CheckStatus.Ok).Select(r => $"{r.Section} {r.Result.Status} {r.Result.Utilization:P0}").Distinct().ToList();
        Assert.True(failing.Count == 0, string.Join(" · ", failing));

        Assert.True(vm.Registry.Run("model.connections"));
        await vm.Connections!.GenerateCommand.ExecuteAsync(null);
        await vm.RunAnalysisAsync();
        var model = vm.LastResults.Model!;
        var forces = new Reacao.Editor.Results.ResultDesignForces(vm.LastResults);
        // Cada ponta de barra fica numa ligação (ou num nó soldado de tubo).
        var checks = ConnectionChecks.Run(model, forces);
        var bad = checks.Where(r => r.Problem is not null || r.Trail?.Verdict?.Ok != true)
            .Select(r => $"{r.Connection.Node} {(r.Connection as GenericConnection)?.Template}: {r.Problem} {r.Trail?.Verdict?.Utilization:0.00} "
                + string.Join("; ", r.Trail?.All().Where(x => x.Verdict is { Ok: false } && x.Steps.Count == 0).Select(x => $"{x.Title} {x.Verdict!.Utilization:0.00} {x.Comment} [{string.Join(", ", x.Symbols.Select(y => y.Name + "=" + y.Value.ToString("0.###") + " " + y.Meaning))}]") ?? [])
                + " | " + string.Join(",", model.Members.Where(m => m.Start.Id == r.Connection.Node || m.End.Id == r.Connection.Node).Select(m => $"{m.Id}:{m.Design?.Role}"))).ToList();
        Assert.True(bad.Count == 0, string.Join(" · ", bad));
        if (chord is not null)
        {
            var joints = TubeJoints.Check(model, forces);
            Assert.NotEmpty(joints);
            Assert.All(joints, j => Assert.True(j.Utilization <= 1, $"nó {j.Node}: {j.Utilization:0.00}"));
        }
        else
        {
            Assert.NotEmpty(checks);
        }
    }

    // Na triangular de tubo os nós das pontas ficam fora do domínio (15°): as barras atendem, e a tela de verificação mostra os
    // nós soldados como pendência, sem esperar a janela de Ligações.
    [Fact]
    public async Task Tube_joints_out_of_range_show_as_pendency()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "truss");
        foreach (var (name, set) in new (string, Action<Section>)[] { ("Tubo Ø 114,30 x 4,75", x => g.BeamSection = x), ("Tubo Ø 60,30 x 3,00", x => g.BraceSection = x) })
        {
            var sec = ProfileCatalogs.FindAll(name).First(p => p.Designation == name).ToCoreSection();
            g.Sections.Add(sec);
            set(sec);
        }
        Assert.True(g.Generate(), g.Summary);
        var d = vm.Session.Document;
        var top = d.Members.Values.Where(m => m.Design?.Role == MemberRole.Beam && (m.Start.Z > 1e-6 || m.End.Z > 1e-6)).Select(m => m.Id).ToList();
        vm.Session.History.Execute(DrawEdits.AddMemberLoads(d.LoadCases[0].Key, top, LoadDirection.GlobalZ, -0.30 * 5));
        await vm.RunAnalysisAsync();
        await vm.OpenMemberChecksAsync();
        Assert.Contains("nó(s) soldado(s) de tubo não fecham", vm.MemberChecks!.Pendencies);
    }
}

// Gerar sapatas na treliça plana da galeria: os 12 nós são apoios (dez só travados fora do plano) e saíam 12 sapatas, dez delas
// sobrepostas e não verificadas. Só os dois apoios que seguram a vertical (fixo e móvel nas pontas) levam sapata.
public sealed class TrussGalleryFootingsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Footings_go_only_under_supports_that_hold_the_vertical()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "truss");
        Assert.True(g.Generate(), g.Summary);
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults, vm.Message);
        var vertical = vm.Session.Document.Supports.Where(x => x.Value.Fixes[2]).Select(x => x.Key).ToHashSet();
        Assert.Equal(2, vertical.Count);
        Assert.True(vm.Session.Document.Supports.Count > vertical.Count);

        Assert.True(vm.Registry.Run("model.foundations"));
        var f = vm.Foundations!;
        f.Soil = "150";
        f.GenerateFootingsCommand.Execute(null);
        Assert.Equal("", f.Error);
        var d = vm.Session.Document;
        Assert.Equal(vertical, d.Foundations.SelectMany(x => x.Columns.Select(c => c.Node)).ToHashSet());
    }
}
