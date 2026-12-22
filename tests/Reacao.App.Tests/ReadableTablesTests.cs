using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.Views;
using Reacao.App.Views.Panes;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Tabelas da faixa de baixo na janela de 1600 × 940: cabeçalhos e células inteiros, e o painel da conta com uma
// instrução enquanto nenhuma barra está escolhida (antes aparecia uma faixa vermelha vazia).
public class ReadableTablesTests
{
    private static void Dispatch()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    private static List<TextBlock> Shown(Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).ToList();

    [AvaloniaFact]
    public async Task Steel_checks_show_whole_texts_and_ask_for_a_member()
    {
        var store = new UserSettingsStore(Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"), "settings.json"));
        var vm = new MainWindowViewModel(Localizer.Instance, store, (App)Application.Current!);
        var window = new MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        window.Show();

        // Perfil sem catálogo ("não verificada", o texto mais longo da coluna) e uma viga verificada.
        var unknown = ModelFile.FromJson(MemberChecksTests.Beam());
        var member = unknown.GetMember(1);
        unknown.ReplaceMember(new Member(1, member.Start, member.End, new Section("Perfil sem nome", 1e-2, 1e-4, 1e-4, 1e-6), member.Material));
        vm.Session.OpenJson(ModelFile.ToJson(unknown));
        var view = await Check(vm, window);
        Assert.Contains(AssertWhole(view), t => t.Text == Localizer.Instance["checks.status.NotChecked"]);
        vm.Session.OpenJson(MemberChecksTests.Beam());
        view = await Check(vm, window);
        Assert.Contains(AssertWhole(view), t => t.Text!.StartsWith("W 460", StringComparison.Ordinal));

        var hint = Localizer.Instance["trail.sheet.choose"];
        var where = Localizer.Instance["trail.sheet.where"];
        Assert.Contains(Shown(view), t => t.Text == hint);
        Assert.DoesNotContain(Shown(view), t => t.Text == where);
        vm.MemberChecks!.Selected = vm.MemberChecks.Rows[0];
        Dispatch();
        Assert.DoesNotContain(Shown(view), t => t.Text == hint);
        Assert.Contains(Shown(view), t => t.Text == where);
        window.Close();
    }

    private static async Task<MemberChecksView> Check(MainWindowViewModel vm, MainWindow window)
    {
        vm.RunAnalysisNow();
        await vm.OpenMemberChecksAsync();
        Dispatch();
        return Assert.Single(window.GetVisualDescendants().OfType<MemberChecksView>());
    }

    private static List<TextBlock> AssertWhole(MemberChecksView view)
    {
        var texts = Shown(view.GetVisualDescendants().OfType<DataGrid>().Single(g => g.Name == "CheckGrid"));
        Assert.Contains(texts, t => t.Text == Localizer.Instance["checks.col.utilization"]);
        Assert.All(texts, t => Assert.True(t.TextLayout.Width <= t.Bounds.Width + 0.5,
            $"\"{t.Text}\" cortado: {t.TextLayout.Width:0} em {t.Bounds.Width:0} px"));
        return texts;
    }
}
