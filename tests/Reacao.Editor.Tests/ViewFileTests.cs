using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Formato 9 (ADR 0039; issue #95): vistas com nome guardadas no <c>.reacao</c>, com os nomes do issue. Só desenho:
/// o cálculo as ignora. A edição (salvar, renomear, apagar) tem desfazer, como as camadas.
/// </summary>
public sealed class ViewFileTests
{
    private static string Example([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", "galpao-20x18.reacao"));

    private static readonly ModelView[] Sample =
    [
        new("Cobertura", ModelViewKind.Plan, Plane: 6),
        new("Pórtico B", ModelViewKind.Elevation, Plane: 6, Camera: new ViewCamera([10, 6, 3.5], -90, 0, 12), Depth: 3),
        // Corte inclinado desenhado na planta, com faixa de 0,5 m.
        new("Corte inclinado", ModelViewKind.Section, CutLine: new CutLine(0, 0, 20, 18, 0.5)),
        new("Água esquerda", ModelViewKind.Plane, Points: [[0, 0, 6], [0, 18, 6], [10, 0, 7.8]]),
        new("Pórtico 1 em 3D", ModelViewKind.ThreeD, Elements: new ViewElements(Members: [1, 2, 3]), Camera: new ViewCamera([10, 0, 3], 30, 35.26, 15, true)),
    ];

    private static StructuralModel WithViews()
    {
        var model = ModelFile.FromJson(File.ReadAllText(Example()));
        foreach (var v in Sample)
            model.AddView(v);
        return model;
    }

    [Fact]
    public void Formato_9_vai_e_volta_com_os_nomes_do_issue()
    {
        var json = ModelFile.ToJson(WithViews());
        Assert.Contains($"\"format\": {ModelFile.FormatVersion}", json);
        Assert.True(ModelFile.FormatVersion >= 9);
        foreach (var key in new[] { "vistas", "nome", "tipo", "plano", "linhaDeCorte", "profundidade", "pontos", "elementos", "barras", "camera", "alvo", "azimute", "elevacao", "altura", "perspectiva" })
            Assert.Contains($"\"{key}\"", json);
        foreach (var kind in new[] { "3d", "planta", "elevacao", "corte", "plano" })
            Assert.Contains($"\"tipo\": \"{kind}\"", json);

        var copy = ModelFile.FromJson(json, out var none);
        Assert.Null(none);
        Assert.Equal(json, ModelFile.ToJson(copy));
        Assert.Equal(Sample.Select(v => v.Name), copy.Views.Select(v => v.Name));

        // A linha inclinada volta como foi desenhada.
        Assert.Equal(new CutLine(0, 0, 20, 18, 0.5), copy.Views[2].CutLine);
        Assert.Equal([10, 0, 7.8], copy.Views[3].Points![2]);
        Assert.Equal(3, copy.Views[1].Depth);
        Assert.Equal([1, 2, 3], copy.Views[4].Elements!.Members!);
        Assert.True(copy.Views[4].Camera!.Perspective);
    }

    [Fact]
    public void Formato_8_migra_sem_vistas_e_arquivo_sem_vistas_fica_sem_a_chave()
    {
        var root = JsonNode.Parse(File.ReadAllText(Example()))!.AsObject();
        root["format"] = 8;
        var model = ModelFile.FromJson(root.ToJsonString(), out var migration);
        Assert.Equal((8, ModelFile.FormatVersion), (migration!.FromVersion, migration.ToVersion));
        Assert.Empty(model.Views);
        Assert.DoesNotContain("\"vistas\"", ModelFile.ToJson(model));
    }

    [Fact]
    public void Nome_repetido_vazio_e_numero_nao_finito_sao_recusados()
    {
        var model = WithViews();
        Assert.Throws<ArgumentException>(() => model.AddView(new ModelView("cobertura", ModelViewKind.Plan))); // sem diferenciar maiúsculas
        Assert.Throws<ArgumentException>(() => model.AddView(new ModelView(" ", ModelViewKind.Plan)));
        Assert.Throws<ArgumentException>(() => model.AddView(new ModelView("X", ModelViewKind.Plan, Plane: double.NaN)));
        Assert.Throws<ArgumentException>(() => model.AddView(new ModelView("X2", ModelViewKind.Plan, Plane: 3, Depth: double.PositiveInfinity)));
        Assert.Throws<ArgumentException>(() => model.AddView(new ModelView("Y", ModelViewKind.Section, CutLine: new CutLine(0, 0, double.PositiveInfinity, 1, 0))));
        Assert.Throws<ArgumentException>(() => model.AddView(new ModelView("Z", ModelViewKind.Plane, Points: [[0, 0, 0], [1, 0, 0]])));
        Assert.Throws<ArgumentException>(() => model.AddView(new ModelView("W", (ModelViewKind)42)));

        // No arquivo: nome repetido e tipo desconhecido são recusados na leitura.
        var json = ModelFile.ToJson(model);
        var repeated = JsonNode.Parse(json)!.AsObject();
        repeated["vistas"]!.AsArray()[1]!["nome"] = "Cobertura";
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(repeated.ToJsonString()));
        var unknown = JsonNode.Parse(json)!.AsObject();
        unknown["vistas"]!.AsArray()[0]!["tipo"] = "isometrica";
        Assert.ThrowsAny<Exception>(() => ModelFile.FromJson(unknown.ToJsonString()));
    }

    [Fact]
    public void Vistas_passam_pela_ponte_e_nao_mudam_o_calculo()
    {
        var model = WithViews();
        var doc = ModelBridge.FromModel(model);
        Assert.Equal(Sample, doc.Views);
        var back = ModelBridge.ToModel(doc);
        Assert.Equal(ModelFile.ToJson(model), ModelFile.ToJson(back));

        var without = doc with { Views = doc.Views.Clear() };
        var a = Results.AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken);
        var b = Results.AnalysisRunner.Run(without, 1, TestContext.Current.CancellationToken);
        var node = doc.Supports.Keys.First();
        Assert.Equal(b.States[0].State!.Reaction(node).Fz, a.States[0].State!.Reaction(node).Fz);
    }

    [Fact]
    public void Salvar_renomear_e_apagar_tem_desfazer()
    {
        var h = new DocumentHistory(ModelBridge.FromModel(ModelFile.FromJson(File.ReadAllText(Example()))));
        var cut = new ModelView("Corte 1", ModelViewKind.Section, CutLine: new CutLine(0, 6, 20, 6, 0));
        Assert.True(h.Execute(ViewEdits.Save(cut)));
        Assert.Equal("Corte 2", ViewEdits.NextName(h.Current, "Corte"));

        // Salvar de novo com o mesmo nome troca (a câmera nova fica), sem duplicar.
        h.Execute(ViewEdits.Save(cut with { Name = "corte 1", Camera = new ViewCamera([0, 0, 0], 0, 0, 10) }));
        var saved = Assert.Single(h.Current.Views);
        Assert.Equal("Corte 1", saved.Name);
        Assert.NotNull(saved.Camera);

        h.Execute(ViewEdits.Save(new ModelView("Cobertura", ModelViewKind.Plan, Plane: 6)));
        Assert.Equal("views.error.duplicate", ViewEdits.NameProblem(h.Current, "cobertura"));
        Assert.Throws<InvalidOperationException>(() => ViewEdits.Rename("Corte 1", "Cobertura").Apply(h.Current));
        Assert.Throws<InvalidOperationException>(() => ViewEdits.Save(new ModelView("Ruim", ModelViewKind.Plan, Plane: double.NaN)).Apply(h.Current));

        h.Execute(ViewEdits.Rename("Corte 1", "Corte do pórtico B"));
        h.Execute(ViewEdits.Delete("Cobertura"));
        Assert.Equal(["Corte do pórtico B"], h.Current.Views.Select(v => v.Name));
        h.Undo();
        h.Undo();
        Assert.Equal(["Corte 1", "Cobertura"], h.Current.Views.Select(v => v.Name));
        h.Undo();
        h.Undo();
        Assert.Equal(["Corte 1"], h.Current.Views.Select(v => v.Name));
        Assert.Null(h.Current.Views[0].Camera);
    }

    [Fact]
    public void Formato_10_guarda_as_mascaras_e_confere_os_numeros()
    {
        // Máscara DWG no arquivo (ADR 0038, revisão de 06/12): chave "mascaras" só quando há alguma.
        var model = WithViews();
        model.AddUnderlay(new ModelUnderlay("C:/obra/arq.dwg", 0.01, [100, 200], [0, 0, 3], Visible: false, HiddenLayers: ["MOBILIARIO"]));
        var json = ModelFile.ToJson(model);
        foreach (var key in new[] { "mascaras", "arquivo", "escala", "base", "origem", "visivel", "camadasOcultas" })
            Assert.Contains($"\"{key}\"", json);
        var back = ModelFile.FromJson(json).Underlays.Single();
        Assert.Equal(("C:/obra/arq.dwg", 0.01, false), (back.Path, back.Scale, back.Visible));
        Assert.Equal([100.0, 200.0], back.Base);
        Assert.Equal([0.0, 0.0, 3.0], back.Origin);
        Assert.Equal(["MOBILIARIO"], back.HiddenLayers!);
        Assert.DoesNotContain("\"mascaras\"", ModelFile.ToJson(WithViews()));

        Assert.Throws<ArgumentException>(() => new StructuralModel().AddUnderlay(new ModelUnderlay("a.dwg", 0, [0, 0], [0, 0, 0])));
        Assert.Throws<ArgumentException>(() => new StructuralModel().AddUnderlay(new ModelUnderlay("a.dwg", 1, [0], [0, 0, 0])));
        Assert.Throws<ArgumentException>(() => new StructuralModel().AddUnderlay(new ModelUnderlay(" ", 1, [0, 0], [0, 0, 0])));
        Assert.Throws<ArgumentException>(() => new StructuralModel().AddUnderlay(new ModelUnderlay("a.dwg", 1, [0, 0], [0, double.NaN, 0])));
    }
}
