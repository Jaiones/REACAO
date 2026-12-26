using System.Globalization;
using Reacao.Codes.Memorial;
using Reacao.Core.IO;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// O Windows do usuário está em português: <see cref="CultureInfo.CurrentCulture"/> é pt-BR e todo número formatado sem
/// cultura sai com vírgula ("372,5"). A prancha do vento saiu assim no PDF. Cada arquivo e figura exportados precisam sair
/// iguais em pt-BR e na cultura invariante: qualquer diferença é número que dependeu da máquina.
/// </summary>
public sealed class PortugueseCultureExportTests : IDisposable
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static T Under<T>(CultureInfo culture, Func<T> make)
    {
        var (c, ui) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
            return make();
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (c, ui);
        }
    }

    private static void Same(string what, Func<string> make)
    {
        var invariant = Under(CultureInfo.InvariantCulture, make);
        var portuguese = Under(PtBr, make);
        // Hora gravada no arquivo pode virar o segundo entre as duas chamadas (falhou uma vez no CI cheio): uma segunda
        // chamada em pt-BR desempata; a cultura erraria nas duas.
        if (invariant == portuguese || invariant == (portuguese = Under(PtBr, make)))
            return;
        var i = Enumerable.Range(0, Math.Min(invariant.Length, portuguese.Length)).FirstOrDefault(k => invariant[k] != portuguese[k]);
        Assert.Fail($"{what} muda com a cultura da máquina, a partir de: \"{invariant.Substring(Math.Max(0, i - 40), Math.Min(120, invariant.Length - Math.Max(0, i - 40)))}\" " +
                    $"contra \"{portuguese.Substring(Math.Max(0, i - 40), Math.Min(120, portuguese.Length - Math.Max(0, i - 40)))}\"");
    }

    [Fact]
    public void Model_exchange_files_do_not_depend_on_the_machine_culture()
    {
        _s.Vm.Session.OpenJson(Examples.Read("galpao-mezanino.reacao"));
        var model = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);

        Same("Arquivo .reacao", () => ModelFile.ToJson(model));
        Same("CSV do modelo", () => ModelCsv.Write(model));
        Same("Tabela de cargas", () => LoadTableCsv.Export(model.LoadCases, out _));
        // As datas do cabeçalho ($TDCREATE, $TDUPDATE…) mudam a cada gravação: só o valor delas sai da comparação.
        Same("DXF", () => System.Text.RegularExpressions.Regex.Replace(Reacao.Interop.Dxf.DxfModel.Export(model), @"(\$TD[A-Z]+\r?\n\s*\d+\r?\n)[^\r\n]*", "$1#"));
        Same("Script do OpenSees (Python)", () => Reacao.OpenSees.OpenSeesExporter.Export(model,
            [new Reacao.OpenSees.StaticAnalysis(model.LoadCases[0]), new Reacao.OpenSees.ModalRequest(2)]).Script ?? "");
        Same("Script do OpenSees (Tcl)", () => Reacao.OpenSees.OpenSeesExporter.Export(model,
            [new Reacao.OpenSees.StaticAnalysis(model.LoadCases[0])], Reacao.OpenSees.ScriptLanguage.Tcl).Script ?? "");
        foreach (var c in model.Connections.OfType<Reacao.Core.Model.SteelConnection>().Take(3))
            Same($"Figura da ligação {c.Id}", () => Reacao.Connections.Model.ConnectionFigure.Svg(model, c));
        // IFC: identificadores (GUID) e data do cabeçalho mudam a cada exportação; o resto tem de ser igual.
        static string Ifc(string text) => System.Text.RegularExpressions.Regex.Replace(
            System.Text.RegularExpressions.Regex.Replace(text, "'[0-9A-Za-z_$]{22}'", "'#'"), @"FILE_NAME\([^;]*;|IFCOWNERHISTORY\([^;]*;", "#;");
        Same("IFC estrutural", () => Ifc(Reacao.Interop.Ifc.IfcExporter.Export(model).Text));
        Same("Pacote do Revit", () => System.Text.Json.JsonSerializer.Serialize(Reacao.Interop.Revit.RevitExchange.Export(model)));
    }

    [Fact]
    public void Wind_tunnel_case_files_do_not_depend_on_the_machine_culture()
    {
        _s.Vm.Session.OpenJson(Examples.Read("galpao-mezanino.reacao"));
        var model = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
        Assert.NotNull(model.Wind);

        Same("Caso do OpenFOAM", () => string.Join("\n", Reacao.OpenFoam.OpenFoamCaseBuilder.Build(model, 0, Reacao.OpenFoam.OpenFoamLine.OpenCfd).Files
            .OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"== {f.Key}\n{f.Value}")));
    }

    [Fact]
    public void Memorial_html_with_its_figures_does_not_depend_on_the_machine_culture()
    {
        _s.Vm.Session.OpenJson(Examples.Read("galpao-mezanino.reacao"));
        _s.Vm.RunAnalysisNow();
        var model = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
        var set = _s.Vm.LastResults!;

        Same("Memorial (HTML com figuras de ligação, fundação e vento)", () => ProjectMemorial.Build(model, set, ApostilaLevel.Technical).ToHtml());

        // O memorial sai sempre em português (texto com vírgula), mas as coordenadas das figuras são de máquina: com ponto.
        var html = ProjectMemorial.Build(model, set, ApostilaLevel.Technical).ToHtml();
        var svgs = System.Text.RegularExpressions.Regex.Matches(html, "<svg.*?</svg>", System.Text.RegularExpressions.RegexOptions.Singleline);
        Assert.NotEmpty(svgs);
        foreach (System.Text.RegularExpressions.Match svg in svgs)
        {
            foreach (System.Text.RegularExpressions.Match a in System.Text.RegularExpressions.Regex.Matches(svg.Value, "\\b(x|y|x1|y1|x2|y2|cx|cy|r|width|height|stroke-width)=\"([^\"]*)\""))
                Assert.Matches(@"^-?\d+(\.\d+)?$", a.Groups[2].Value);
            foreach (System.Text.RegularExpressions.Match p in System.Text.RegularExpressions.Regex.Matches(svg.Value, "(points|viewBox)=\"([^\"]*)\""))
                Assert.Matches(@"^(-?\d+(\.\d+)?[ ,]?)+$", p.Groups[2].Value.Trim());
        }
    }
}
