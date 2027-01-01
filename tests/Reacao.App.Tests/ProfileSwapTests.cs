using Reacao.App.Services;
using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Troca de perfil pela família do catálogo (pedido do João, 20/12). Mesma viga de MemberChecksTests (W 460 x 52,0, 6 m,
// 20 kN/m: M = qL²/8 = 90 kN·m; Martha, Análise de Estruturas, 2. ed., 2017, cap. 3). A conta da norma é do Reacao.Codes;
// aqui se confere a ordem por massa, o perfil atual igual à verificação da tela e que a troca entra no modelo.
public sealed class ProfileSwapTests : IDisposable
{
    private const double L = 6, Q = 20;

    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Beam()
    {
        var profile = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p : throw new InvalidOperationException();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, L, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam, LateralBuckling = new() { Top = new() { UnbracedLength = 1.5 }, Bottom = new() { UnbracedLength = 1.5 } } },
        });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, false]));
        m.AddSupport(new Support(m.GetNode(2), [false, true, true, true, false, false]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -Q));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        return ModelFile.ToJson(m);
    }

    private sealed class PickLightest : IDialogs
    {
        public ProfileSwapViewModel? Seen { get; private set; }

        public Task<SaveChoice> AskSaveChangesAsync(string projectName) => Task.FromResult(SaveChoice.Cancel);

        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;

        public Task<Section?> PickSectionAsync(string? current, CatalogReference? composite = null, bool lying = false) => Task.FromResult<Section?>(null);

        public async Task<Section?> PickReplacementAsync(ProfileSwapViewModel swap)
        {
            Seen = swap;
            while (swap.IsBusy)
                await Task.Delay(10, TestContext.Current.CancellationToken);
            return swap.Selected?.Section;
        }
    }

    [Fact]
    public async Task Family_is_checked_lightest_first_and_the_choice_goes_into_the_model()
    {
        _s.Vm.Session.OpenJson(Beam());
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("design.steel"));
        await _s.Vm.LastOperation;
        var checks = _s.Vm.MemberChecks!;
        var dialogs = new PickLightest();
        _s.Vm.Dialogs = dialogs;

        checks.Selected = checks.Rows.Single();
        var before = checks.Selected.Utilization!.Value;
        var beforeSwap = _s.Vm.Session.History.Current;
        var swapping = checks.SwapSelectedCommand.ExecuteAsync(null);
        Assert.NotNull(dialogs.Seen); // a janela abre na hora, sem esperar a família terminar
        await swapping;

        var swap = dialogs.Seen!;
        Assert.True(swap.Rows.Count > 3);
        Assert.Equal(swap.Rows.OrderBy(r => r.MassPerMeter).Select(r => r.Designation), swap.Rows.Select(r => r.Designation));
        var current = Assert.Single(swap.Rows, r => r.IsCurrent);
        Assert.Equal("W 460 x 52,0", current.Designation);
        Assert.Equal(before, current.Utilization!.Value, 3);
        // Abre no mais leve que atende: todos os mais leves que ele não atendem.
        var chosen = swap.Selected!;
        Assert.True(chosen.Ok);
        Assert.All(swap.Rows.TakeWhile(r => r != chosen), r => Assert.False(r.Ok));

        Assert.Equal(chosen.Designation, _s.Vm.Session.Document.Members[1].Section.Name);
        // Depois da troca o cálculo e a verificação são refeitos e a tela mostra a barra com o perfil novo.
        Assert.Equal(Reacao.App.ViewModels.ResultsState.Available, _s.Vm.Results);
        Assert.Equal(chosen.Designation, checks.Selected!.Section);
        Assert.Equal(1, checks.Selected.Member);
        var swapped = _s.Vm.Session.History.Current;
        Assert.True(_s.Vm.Session.History.Undo());
        Assert.Same(beforeSwap, _s.Vm.Session.History.Current); // um passo só
        Assert.Equal("W 460 x 52,0", _s.Vm.Session.Document.Members[1].Section.Name);
        Assert.True(_s.Vm.Session.History.Redo());
        Assert.Same(swapped, _s.Vm.Session.History.Current);
    }
}
