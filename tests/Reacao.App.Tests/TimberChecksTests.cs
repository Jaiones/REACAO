using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Design;
using Reacao.Codes.Timber;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Verificação da madeira (NBR 7190-1:2022, ADR 0202) separada das do aço e do concreto: duas vigas biapoiadas de 4 m com
// 3 kN/m na ELU (M = qL²/8, V = qL/2; Martha, Análise de Estruturas, 2. ed., 2017, cap. 3), uma W 460 x 52,0 em A572 Gr. 50
// e outra 15 × 30 cm em D40. A conta da norma é testada no Reacao.Codes; aqui se confere a tela e as opções gravadas.
public sealed class TimberChecksTests : IDisposable
{
    private const double L = 4, Q = 3;

    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Beams()
    {
        var profile = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p : throw new InvalidOperationException();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, L, 0, 0);
        m.AddNode(3, 0, 5, 0);
        m.AddNode(4, L, 5, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam, LateralBuckling = new() { Top = new() { UnbracedLength = 1.0 }, Bottom = new() { UnbracedLength = 1.0 } } },
        });
        var wood = new RectangleSection(0.15, 0.30).ToCoreSection();
        m.AddMember(new Member(2, m.GetNode(3), m.GetNode(4), wood, TimberClasses.D40.ToCoreMaterial(TimberClasses.D40.E0Mean / 16))
        {
            Design = new MemberDesign { Role = MemberRole.Beam },
        });
        foreach (var (a, e) in new[] { (1, 2), (3, 4) })
        {
            m.AddSupport(new Support(m.GetNode(a), [true, true, true, true, false, false]));
            m.AddSupport(new Support(m.GetNode(e), [false, true, true, true, false, false]));
        }

        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -Q));
        q.Add(new MemberUniformLoad(m.GetMember(2), LoadDirection.GlobalZ, -Q));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        return ModelFile.ToJson(m);
    }

    [Fact]
    public async Task Timber_screen_shows_only_timber_members()
    {
        _s.Vm.Session.OpenJson(Beams());
        Assert.False(_s.Vm.Registry.Get("design.timber").IsEnabled);
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.HasResults, _s.Vm.Message);

        Assert.True(_s.Vm.Registry.Run("design.steel"));
        await _s.Vm.LastOperation;
        Assert.Equal(1, Assert.Single(_s.Vm.MemberChecks!.Rows).Member);

        Assert.True(_s.Vm.Registry.Run("design.timber"));
        await _s.Vm.LastOperation;
        var vm = _s.Vm.TimberChecks!;
        var row = Assert.Single(vm.Rows);
        Assert.Equal(2, row.Member);
        var forces = new ResultDesignForces(_s.Vm.ResultsView.Set);
        var direct = Assert.Single(new TimberMemberDesigner().Check(ModelBridge.ToModel(_s.Vm.Session.Document), forces, [2],
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(CheckStatus.Ok, direct.Status); // verificada de fato (D40 e retângulo lidos do arquivo)
        Assert.Equal(Math.Round(direct.Utilization, 3), row.Utilization);
        Assert.Equal(MemberChecksViewModel.ColorOf(direct), _s.Vm.Display.MemberColorOverride![2]);
        Assert.Null(vm.SwapProfile); // a troca de perfil é do aço

        vm.Selected = row;
        Assert.Contains(direct.Governing!.Title, vm.Trail);
        Assert.Equal([2], _s.Vm.Interaction.Selection.Members);
    }

    [Fact]
    public void Timber_page_writes_the_NBR_7190_options_to_every_timber_criterion()
    {
        _s.Vm.Session.OpenJson(Beams());
        _s.Vm.OpenCriteria(CriteriaSection.Timber);
        var c = _s.Vm.Criteria!;
        Assert.False(c.HasTimberCriteria);
        Assert.True(c.CanEditTimber); // a barra de madeira sem critério ganha o do tipo dela ao escolher a opção
        Assert.Equal(1, c.TimberLoadClass); // padrão: longa duração
        Assert.Equal(5, c.TimberLoadClasses.Count);

        c.TimberLoadClass = 3;
        Assert.True(c.HasTimberCriteria);
        c.TimberMoisture = 2;
        c.TimberGlued = true;

        var model = ModelBridge.ToModel(_s.Vm.Session.Document);
        var criteria = TimberCriteria.For(model, model.GetMember(2));
        Assert.Equal(TimberLoadClass.Short, criteria.Load);
        Assert.Equal(3, criteria.Moisture);
        Assert.Equal(TimberProduct.Glued, criteria.Product);

        c.Refresh(_s.Vm.Session.Document);
        Assert.Equal(3, c.TimberLoadClass);
        Assert.True(c.TimberGlued);
    }

    [Fact]
    public async Task Memorial_includes_the_timber_member()
    {
        _s.Vm.Session.OpenJson(Beams());
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("report.memorial"));
        var doc = (await _s.Vm.Memorial!.BuildAsync())!;
        var wood = Assert.Single(doc.Elements, e => e.Name.StartsWith("Barra 2 ", StringComparison.Ordinal));
        Assert.NotEmpty(wood.Checks);
        Assert.Equal(CheckStatus.Ok, wood.Status);
    }
}
