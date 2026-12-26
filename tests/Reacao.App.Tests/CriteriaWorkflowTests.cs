using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

public sealed class CriteriaWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private CriteriaViewModel C => _s.Vm.Criteria!;

    [Fact]
    public async Task Criteria_tab_commands_open_the_document_on_each_section()
    {
        await _s.Vm.OpenExampleAsync();
        foreach (var id in new[] { "criteria.project", "criteria.actions", "criteria.equations", "criteria.check" })
            Assert.Equal(Reacao.App.Commands.CommandStatus.Ready, _s.Vm.Registry.Get(id).Status);
        // Aço, vento, sismo e túnel já existem: nenhum botão deles fica como "previsto" (enganava o usuário).
        foreach (var id in new[] { "criteria.steel", "criteria.wind", "criteria.seismic", "loads.windTunnel" })
            Assert.Equal(Reacao.App.Commands.CommandStatus.Ready, _s.Vm.Registry.Get(id).Status);
        _s.Vm.Registry.Run("criteria.steel");
        Assert.Equal((int)CriteriaSection.Steel, C.SelectedSection);
        Assert.All(C.Codes, c => Assert.True(c.Available));
        Assert.DoesNotContain(C.Codes, c => c.Status.Contains("Prevista", StringComparison.Ordinal));

        _s.Vm.Registry.Run("criteria.equations");
        Assert.Contains(C, _s.Vm.Dock.Views!.VisibleDockables!);
        Assert.Equal((int)CriteriaSection.Equations, C.SelectedSection);
        _s.Vm.Registry.Run("criteria.project");
        Assert.Equal((int)CriteriaSection.General, C.SelectedSection);
        Assert.Equal("Configuração do projeto", C.Title);
    }

    [Fact]
    public async Task General_data_is_saved_in_the_file_and_comes_back()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.OpenCriteria(CriteriaSection.General);
        var work = C.General.OfType<TextField>().First(f => f.Label == "Obra");
        work.Text = "Galpão 20 × 18 m";
        work.Commit();
        var crea = C.General.OfType<TextField>().First(f => f.Label.StartsWith("Registro", StringComparison.Ordinal));
        crea.Text = "CREA-PA 123456";
        crea.Commit();
        Assert.Equal("Galpão 20 × 18 m", _s.Vm.Session.Document.Project.Work);
        Assert.Contains(C.Codes, c => c.Designation == "ABNT NBR 8681:2025" && c.Available);
        Assert.Contains(C.Codes, c => c.Designation == "ABNT NBR 8800" && c.Available);

        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"reacao-criterios-{Guid.NewGuid():N}.reacao");
        try
        {
            _s.Vm.Session.Save(path);
            _s.Vm.Session.Open(path);
            Assert.Equal("CREA-PA 123456", _s.Vm.Session.Document.Project.Registration);
            Assert.Equal("CREA-PA 123456", C.General.OfType<TextField>().First(f => f.Label.StartsWith("Registro", StringComparison.Ordinal)).Text);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Levels_show_more_options_and_expert_overrides_coefficients()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.OpenCriteria(CriteriaSection.Actions);
        Assert.Equal("ABNT NBR 8681:2025", C.SelectedCode!.Label);
        Assert.Equal("Básico", C.SelectedLevel!.Label);
        var basic = C.Options.Count;
        Assert.True(basic >= 2);

        // Opção pela lista: material da estrutura metálica.
        var structure = (ChoiceField)C.Options.Single(o => o.Key == "estrutura").Field;
        structure.Selected = structure.Items.Single(i => i.Label == "Metálica");
        Assert.Equal("metalica", _s.Vm.Session.Document.Criteria!.Options["estrutura"]);

        C.SelectedLevel = C.Levels.Single(l => l.Value == CriteriaLevel.Advanced);
        Assert.True(C.Options.Count > basic);
        Assert.Empty(C.Coefficients);

        var levels = C.Levels.ToList();
        C.SelectedLevel = C.Levels.Single(l => l.Value == CriteriaLevel.Expert);
        Assert.True(C.IsExpert);
        // A caixa de nível continua com a escolha (a lista não é refeita e a seleção não se perde).
        Assert.Equal(levels, C.Levels);
        Assert.Equal(CriteriaLevel.Expert, C.SelectedLevel!.Value);
        Assert.NotEmpty(C.Coefficients);
        var row = C.Coefficients[0];
        Assert.StartsWith("γ · ", row.Label, StringComparison.Ordinal);
        // Justificativa antes do valor e valor com vírgula.
        row.Justification = "Peças com controle de fabricação";
        row.Adopted = (row.CodeValue + 0.1).ToString("0.###", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        var o = Assert.Single(_s.Vm.Session.Document.Criteria!.Overrides);
        Assert.Equal(row.Symbol, o.Key);
        Assert.Equal(row.CodeValue + 0.1, o.Value, 9);
        Assert.Equal("Peças com controle de fabricação", o.Justification);
        C.Coefficients[0].Adopted = "abc"; // texto que não é número não muda nada
        Assert.Single(_s.Vm.Session.Document.Criteria!.Overrides);
        Assert.True(C.Coefficients[0].IsOverridden);
        Assert.Contains(C.Issues, i => i.IsDeviation); // trocar coeficiente é desvio da norma

        Assert.NotEmpty(C.CaseCoefficients);
        Assert.Contains(C.CaseCoefficients, c => c.Case.StartsWith("G", StringComparison.Ordinal) && c.Coefficients.Contains('='));

        _s.Vm.Registry.Run("edit.undo");
        Assert.Empty(_s.Vm.Session.Document.Criteria!.Overrides);
    }

    [Fact]
    public async Task Equations_cite_the_items_of_the_generated_combinations()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.OpenCriteria(CriteriaSection.Equations);
        Assert.Equal(6, C.Equations.Count);
        Assert.Equal("ABNT NBR 8681:2025, 5.1.3.1", C.Equations[0].Reference);
        Assert.Contains("ψ_{0,j}", C.Equations[0].Formula);
        Assert.Equal(10, C.Symbols.Count);
        Assert.True(C.Applied.Count > 10);
        Assert.StartsWith("ELU-N 1", C.Applied[0].Name);
        Assert.Contains("·G", C.Applied[0].Expression);

        // Os itens das equações batem com os que o gerador da norma cita em cada combinação.
        var model = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
        var set = Reacao.Codes.Nbr.Nbr8681.Edition2025.Generate(model, Reacao.Codes.Nbr.Nbr8681.Edition2025.NewCriteria());
        foreach (var g in set.Combinations)
            Assert.Equal(CriteriaViewModel.Items[g.Kind], g.Rule.Item);
    }

    [Fact]
    public void Formula_parts_separate_subscripts()
    {
        var parts = Reacao.App.Views.Controls.FormulaBlock.Parse("F_{d} = γ_{q}·F_{Q,1,k}");
        Assert.Equal([("F", false), ("d", true), (" = γ", false), ("q", true), ("·F", false), ("Q,1,k", true)], parts);
    }

    [Fact]
    public async Task Checking_criteria_fills_the_messages_pane()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("criteria.check");
        Assert.StartsWith("Critérios conferidos", _s.Vm.Message);
        Assert.NotEmpty(_s.Vm.Dock.Messages!.Rows); // observações: classes adotadas pela norma
    }
}
