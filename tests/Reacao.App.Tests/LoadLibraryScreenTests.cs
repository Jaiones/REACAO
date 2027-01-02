using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Biblioteca de cargas pela tela (ADR 0297): buscar, lançar na seleção, conferir com as cores e cadastrar carga própria.
public sealed class LoadLibraryScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [AvaloniaFact]
    public async Task Wind_cases_are_audited_panel_by_panel()
    {
        // O exemplo completo tem o vento gerado nos 6 panos: um caso por vez, cada pano com a pressão normal e a cor dela.
        await _s.Vm.OpenExampleAsync(Reacao.App.ViewModels.MainWindowViewModel.FullExample);
        Assert.True(_s.Vm.Registry.Run("loads.audit"));
        var vm = _s.Vm.LoadLibrary!;
        var filter = vm.AuditFilters.First(f => f.Label.StartsWith("Vento: Vento 0° Cpi +0.2", StringComparison.Ordinal));
        vm.AuditFilter = filter;
        Assert.NotEmpty(vm.Lines);
        Assert.All(vm.Lines, l => Assert.Equal(LoadAuditKind.Pressure, l.Row.Kind));
        Assert.Equal(6, vm.Lines.Sum(l => l.Row.Count));
        Assert.Contains(vm.Lines, l => l.Title == "Vento: sucção");
        Assert.StartsWith("6 pano(s) com vento", vm.AuditSummary);
        Assert.Equal(6, vm.Painting!.Panels.Count);
    }

    [AvaloniaFact]
    public async Task Find_apply_and_audit_a_use_load()
    {
        await _s.Vm.OpenExampleAsync(Reacao.App.ViewModels.MainWindowViewModel.FullExample);
        Assert.True(_s.Vm.Registry.Run("loads.library"));
        var vm = _s.Vm.LoadLibrary!;
        Assert.Equal(LoadFamily.Use, vm.Family!.Value);
        vm.Search = "dormitorios resid"; // sem acento e em qualquer ordem
        vm.Selected = Assert.Single(vm.Items);
        Assert.Equal("1,5 kN/m²", vm.Selected.Value);
        Assert.False(vm.CanApply); // nada selecionado

        var slab = _s.Vm.Session.Document.Plates.Values.First(p => p.Kind == PlateKind.Slab).Id;
        _s.Vm.Interaction.Selection = SelectionSet.Of(plates: [slab]);
        Assert.True(vm.CanApply, vm.Preview);
        vm.Case = vm.Cases[^1]; // caso novo
        vm.ApplyCommand.Execute(null);
        var made = _s.Vm.Session.Document.LoadCases[^1];
        Assert.Equal((LoadNature.Variable, 1), (made.Nature, made.Loads.Count));
        Assert.Equal(made.Key, vm.Case!.Value);

        Assert.True(_s.Vm.Registry.Run("loads.audit"));
        vm.AuditFilter = vm.AuditFilters.Single(f => f.Value == "case:" + made.Key);
        var line = Assert.Single(vm.Lines);
        Assert.Equal(("Edifícios residenciais: Dormitórios", "1,5 kN/m²", "Da biblioteca"), (line.Title, line.Value, line.Status));
        Assert.Equal(line.Row.Color, _s.Vm.Display.PlateColorOverride![slab]);
        Assert.Equal("Dormitórios 1,5", _s.Vm.Display.LoadLabels![(false, slab)]);
        _s.Vm.Interaction.Selection = SelectionSet.Empty;
        vm.Line = line;
        Assert.Equal([slab], _s.Vm.Interaction.Selection.Plates);

        // Desfazer chega à conferência; voltar à biblioteca devolve as cores normais.
        _s.Vm.Session.History.Undo();
        Assert.DoesNotContain(vm.Lines, l => l.Title == line.Title);
        vm.ShowsLibrary = true;
        Assert.Null(_s.Vm.Display.PlateColorOverride);
        Assert.Null(_s.Vm.Display.LoadLabels);
    }

    [AvaloniaFact]
    public async Task Typed_wall_is_identified_from_the_library_with_its_height()
    {
        await _s.Vm.OpenExampleAsync(Reacao.App.ViewModels.MainWindowViewModel.FullExample);
        var d = _s.Vm.Session.Document;
        var beam = d.Members.Values.First(m => Math.Abs(m.Start.Z - m.End.Z) < 1e-9).Id;
        _s.Vm.Session.History.Execute(PropertyEdits.AddLoadCase("Alvenaria", LoadNature.Permanent));
        var key = _s.Vm.Session.Document.LoadCases[^1].Key;
        var wall = LoadLibrary.Nbr.First(i => i.Family == LoadFamily.Walls);
        _s.Vm.Session.History.Execute(DrawEdits.AddMemberLoads(key, [beam], new MemberLoadSpec { Value = 2.5 * wall.Value }));

        _s.Vm.Registry.Run("loads.audit");
        var vm = _s.Vm.LoadLibrary!;
        vm.Family = vm.Families.Single(f => f.Value == LoadFamily.Walls);
        vm.Selected = vm.Items.Single(i => i.Item.Id == wall.Id);
        vm.AuditFilter = vm.AuditFilters.Single(f => f.Value == "case:" + key);
        vm.Line = Assert.Single(vm.Lines);
        Assert.Equal("Sem item da biblioteca", vm.Line.Status);
        vm.IdentifyCommand.Execute(null);
        var line = Assert.Single(vm.Lines);
        Assert.Equal((wall.Name, "Da biblioteca"), (line.Title, line.Status));
        Assert.Contains("× 2,5 m", line.Value);
        Assert.Contains(wall.Name, _s.Vm.Display.MemberHoverNotes![beam]);
    }

    [AvaloniaFact]
    public void Own_load_is_kept_for_the_next_project()
    {
        _s.Vm.OpenLoadLibrary(audit: false);
        var vm = _s.Vm.LoadLibrary!;
        vm.AddCustomCommand.Execute(null);
        Assert.Equal("Dê um nome à carga.", vm.Message);
        (vm.NewName, vm.NewValue) = ("Telha sanduíche 30 mm", "0,12");
        vm.AddCustomCommand.Execute(null);
        Assert.Equal((LoadFamily.Custom, 0.12, false), (vm.Selected!.Item.Family, vm.Selected.Item.Value, vm.Selected.Item.Variable));

        using var w = new ViewWindow(vm);
        var again = Reacao.App.Settings.UserLoadStore.Beside(_s.Vm.ProfileStore);
        Assert.Equal("Telha sanduíche 30 mm", Assert.Single(again.Load().Loads).Name);
        vm.DeleteCustomCommand.Execute(null);
        Assert.Empty(again.Load().Loads);

        // Arquivo estragado não é sobrescrito.
        File.WriteAllText(again.Path, "{");
        var broken = new Reacao.App.ViewModels.Panes.LoadLibraryViewModel(_s.L, () => _s.Vm.Session.Document, () => SelectionSet.Empty, _ => { }, _ => true, again)
        {
            NewName = "X", NewValue = "1",
        };
        broken.AddCustomCommand.Execute(null);
        Assert.Equal("{", File.ReadAllText(again.Path));
    }

    /// <summary>A tela abre sem erro com as duas abas.</summary>
    private sealed class ViewWindow : IDisposable
    {
        private readonly Avalonia.Controls.Window _w;

        public ViewWindow(Reacao.App.ViewModels.Panes.LoadLibraryViewModel vm)
        {
            _w = new Avalonia.Controls.Window { Width = 1300, Height = 420, Content = new Reacao.App.Views.Panes.LoadLibraryView { DataContext = vm } };
            _w.Show();
            vm.ShowsAudit = true;
            _w.UpdateLayout();
            vm.ShowsAudit = false;
            _w.UpdateLayout();
            Assert.NotNull(_w.CaptureRenderedFrame());
        }

        public void Dispose() => _w.Close();
    }
}
