using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Codes.Design;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Perfis que o usuário cria (cadastro por cotas e compostos): verificação pela norma, troca de perfil e arquivo. Viga
// de 4 m, 5 kN/m e 20 kN de compressão; as contas da norma são do Reacao.Codes, aqui se confere o caminho.
[Collection(nameof(UserProfileRegistry))]
public sealed class UserAndCompositeProfilesTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose()
    {
        UserProfileRegistry.Shared.Set([]);
        _s.Dispose();
    }

    private static CompositeSection Composite(string designation, CompositeArrangement arrangement, CompositeData? data = null) =>
        new(ProfileCatalogs.FindAll(designation).First(), arrangement, CompositeConnection.Welded, data);

    private async Task<(MemberCheckResult Check, ProfileSwapViewModel Swap)> Run(Section section)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 4, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), section, SteelGrades.A572Grade50.ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, false]));
        m.AddSupport(new Support(m.GetNode(2), [true, true, true, true, false, false]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -5));
        q.Add(new NodalLoad(m.GetNode(2), Fx: -20));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        _s.Vm.RunAnalysisNow();
        var model = _s.Vm.Session.BuildModel();
        var forces = new ResultDesignForces(_s.Vm.ResultsView.Set);
        var check = MemberChecksViewModel.Steel(model).Check(model, forces, [1], TestContext.Current.CancellationToken).Single();
        var swap = new ProfileSwapViewModel(Reacao.App.Localization.Localizer.Instance, 1, _s.Vm.Session.Document, forces);
        if (swap.HasFamily)
            await swap.LoadAsync(TestContext.Current.CancellationToken);
        return (check, swap);
    }

    [Fact]
    public async Task Perfil_cadastrado_pelo_usuario_e_verificado_e_aparece_na_troca()
    {
        UserProfileRegistry.Shared.Set([new UserProfile("VS teste 400", "I", new Dictionary<string, double> { ["d"] = 400, ["bf"] = 200, ["tw"] = 8, ["tf"] = 12.5 })]);
        var section = UserProfileRegistry.Shared.Find("VS teste 400")!.ToCoreSection();
        Assert.Equal(UserProfiles.CatalogName, section.Profile!.Catalog);
        Assert.Equal(section.Profile, ModelFile.FromJson(ModelFile.ToJson(SingleMember(section))).GetMember(1).Section.Profile);

        var (check, swap) = await Run(section);
        Assert.Equal(SteelDesignCode.Nbr8800, check.Code);
        Assert.NotEmpty(check.Checks);
        Assert.Single(swap.Rows, r => r.IsCurrent);
    }

    // Corrida do CI (#1284): outra thread lendo o cadastro enquanto ele troca guardava um segundo catálogo, e o perfil
    // achado deixava de estar no ProfileCatalogs.User (a seção saía sem a referência ao catálogo).
    [Fact]
    public async Task Cadastro_lido_por_outra_thread_enquanto_troca_mantem_a_referencia_do_perfil()
    {
        var profile = new UserProfile("VS corrida 300", "I", new Dictionary<string, double> { ["d"] = 300, ["bf"] = 150, ["tw"] = 6.3, ["tf"] = 9.5 });
        var stop = false;
        var readers = Enumerable.Range(0, 3).Select(r => Task.Run(() =>
        {
            while (!Volatile.Read(ref stop))
                _ = UserProfileRegistry.Shared.Library;
        }, TestContext.Current.CancellationToken)).ToList();
        var lost = 0;
        for (var i = 0; i < 300; i++)
        {
            UserProfileRegistry.Shared.Set([]);
            UserProfileRegistry.Shared.Set([profile]);
            if (UserProfileRegistry.Shared.Find(profile.Designation)!.ToCoreSection().Profile is null)
                lost++;
        }

        Volatile.Write(ref stop, true);
        await Task.WhenAll(readers);
        Assert.Equal(0, lost);
    }

    [Theory]
    [InlineData("L 50,80 x 6,35", CompositeArrangement.DoubleTee)]
    [InlineData("U 152,40 x 12,20", CompositeArrangement.DoubleI)]
    [InlineData("U 152,40 x 12,20", CompositeArrangement.DoubleBox)]
    public async Task Composta_troca_pela_mesma_disposicao(string designation, CompositeArrangement arrangement)
    {
        var section = CompositeReferences.ToSection(Composite(designation, arrangement, arrangement == CompositeArrangement.DoubleTee ? new CompositeData { Separation = 8 } : null));
        var (check, swap) = await Run(section);

        Assert.Equal(SteelDesignCode.Nbr8800, check.Code);
        Assert.True(swap.Rows.Count > 3);
        // Todas as linhas na mesma disposição, com a massa das duas peças.
        Assert.All(swap.Rows, r => Assert.Equal(arrangement.ToString(), r.Section.Profile!.Arrangement));
        var current = Assert.Single(swap.Rows, r => r.IsCurrent);
        Assert.Equal(section.Area * CatalogProfile.SteelDensity, current.MassPerMeter, 6);
    }

    [Fact]
    public async Task Composta_fora_do_alcance_da_norma_fica_sem_verificacao_sem_derrubar_a_tela()
    {
        // Só a platabanda de cima: I monossimétrico com α_y fora de D.2.8 (0,1 a 0,9).
        var section = CompositeReferences.ToSection(Composite("W 310 x 38,7", CompositeArrangement.FlangePlates, new CompositeData { PlateWidth = 200, PlateThickness = 12.5 }));
        var (check, _) = await Run(section);
        Assert.Contains(check.Notes, n => n.Id == "FORA_DO_ALCANCE_DA_NORMA");
    }

    private static StructuralModel SingleMember(Section section)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 4, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), section, SteelGrades.A572Grade50.ToCoreMaterial()));
        return m;
    }
}
