using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Reacao.App.Services;
using Reacao.Interop.Dxf;
using Reacao.Interop.Ifc;
using Reacao.Interop.Revit;

namespace Reacao.App.ViewModels;

// Importar e exportar o modelo em IFC (ADR 0150), DXF (ADR 0152) e pacote do Revit (ADR 0180), todos do Reacao.Interop, e CSV (ModelCsv, roteiro 6.3).
public sealed partial class MainWindowViewModel
{
    public void ImportModel(string extension) => Track(ImportModelAsync(extension));

    public void ExportModel(string extension) => Track(ExportModelAsync(extension));

    /// <summary>
    /// Lê o arquivo e abre o modelo como projeto novo, não salvo (o aberto antes pede para salvar). Os avisos da leitura
    /// vão para a barra de mensagens; erro de leitura abre o diálogo e não troca nada.
    /// </summary>
    public async Task ImportModelAsync(string extension, string? path = null)
    {
        if (!await ConfirmDiscardAsync())
            return;
        path ??= await Files.PickExchangeOpenAsync(extension);
        if (path is null)
            return;
        StructuralModel model;
        IReadOnlyList<string> warnings;
        try
        {
            var text = await File.ReadAllTextAsync(path);
            if (extension == "ifc")
            {
                var r = IfcImporter.Import(text);
                (model, warnings) = (r.Model, r.Warnings);
                // Nós no meio das barras (grelha gravada sem dividir as vigas): o usuário decide se divide.
                if (r.NodesOnMembers > 0 && await Dialogs.AskYesNoAsync(_l["exchange.ifc.split.title"],
                        _l.Format("exchange.ifc.split.message", r.NodesOnMembers), _l["exchange.ifc.split.yes"], _l["exchange.ifc.split.no"]))
                {
                    // shortcut: a divisão olha todo nó contra toda barra; em modelo de dezenas de milhares de barras leva tempo.
                    var split = Reacao.Core.Meshing.PanelMesher.SplitMembersAtNodes(model, IfcImporter.OnAxis);
                    warnings = [_l.Format("exchange.ifc.split.done", split.Count, split.Values.Sum(p => p.Count)),
                        .. warnings.Where(w => !w.Contains("sem dividi-las", StringComparison.Ordinal))];
                }
            }
            else if (extension == "dxf")
            {
                // A camada diz a seção pelo catálogo, também o dos perfis do usuário; o material é um só (A572 grau 50), trocado depois na tela.
                var steel = SteelGrades.A572Grade50;
                var r = DxfModel.Import(text, name => (ProfileCatalogs.FindAll(name).FirstOrDefault()
                        ?? (ProfileCatalogs.User is { } user && user.TryFind(name, out var own) ? own : null))?.ToCoreSection(),
                    steel.ToCoreMaterial());
                // Primeiro aviso: um f_y maior que o real verificaria contra a segurança sem que o usuário perceba.
                (model, warnings) = (r.Model, [_l.Format("exchange.dxf.material", steel.Name, Math.Round(steel.Fy / 1000)), .. r.Warnings]);
            }
            else if (extension == RevitPackage.Extension)
            {
                (model, warnings) = RevitProfiles.Import(RevitPackage.FromJson(text));
            }
            else
            {
                var r = ModelCsv.Read(text);
                if (r.Model is null)
                    throw new InvalidDataException(string.Join(Environment.NewLine,
                        r.Errors.Take(8).Select(e => _l.Format("exchange.csv.error", e.Line, e.Message))));
                (model, warnings) = (r.Model, []);
            }
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException
                                       or ArgumentException or FormatException)
        {
            await Dialogs.ShowErrorAsync(_l["exchange.import.error"], e.Message);
            return;
        }

        _refitViews = true;
        Session.OpenJson(ModelFile.ToJson(model));
        ExampleName = Path.GetFileNameWithoutExtension(path);
        RefreshTexts();
        Message = _l.Format("exchange.imported", model.Nodes.Count, model.Members.Count, warnings.Count) +
            (warnings.Count > 0 ? " " + string.Join(" ", warnings.Take(3)) : "") +
            (CatalogLinkMessage() is { Length: > 0 } links ? " " + links : "");
    }

    public void UpdateFromRevit() => Track(UpdateFromRevitAsync());

    /// <summary>Atualiza o modelo aberto pelo pacote do Revit, num passo do desfazer; cargas e critérios ficam (ADR 0180).</summary>
    public async Task UpdateFromRevitAsync(string? path = null)
    {
        path ??= await Files.PickExchangeOpenAsync(RevitPackage.Extension);
        if (path is null)
            return;
        RevitUpdate update;
        try
        {
            update = RevitEdits.Update(Session.Document, RevitPackage.FromJson(await File.ReadAllTextAsync(path)));
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException
                                       or ArgumentException or FormatException)
        {
            await Dialogs.ShowErrorAsync(_l["exchange.import.error"], e.Message);
            return;
        }

        Session.History.Execute(RevitEdits.Command(update));
        Message = string.Join(" ", new[] { _l.Format("exchange.updated", update.Added, update.Changed, update.Unchanged, update.Warnings.Count) }
            .Concat(update.NotInRevit.Count > 0 ? [_l.Format("exchange.updated.missing", string.Join(", ", update.NotInRevit.Take(20)))] : [])
            .Concat(update.Warnings.Take(3)));
    }

    /// <summary>Chave do IFC físico (peças com volume, para compatibilizar); grava um .ifc separado do analítico.</summary>
    public const string PhysicalIfc = "ifc-fisico";

    /// <summary>Grava o modelo aberto; os avisos (o que o formato não leva) vão para a barra de mensagens.</summary>
    public async Task ExportModelAsync(string extension, string? path = null)
    {
        var physical = extension == PhysicalIfc;
        var name = Session.FileName ?? ExampleName ?? _l["title.untitled"];
        path ??= await Files.PickExchangeSaveAsync(physical ? Path.GetFileNameWithoutExtension(name) + "-fisico" : name, physical ? "ifc" : extension);
        if (path is null)
            return;
        try
        {
            // Contorno e família de Revit do perfil do usuário saem do cadastro do documento.
            using var profiles = ProfileScope.For(Session.Document);
            var model = ModelBridge.ToModel(Session.Document);
            IReadOnlyList<string> warnings = [];
            string text;
            if (extension == "ifc")
            {
                var r = IfcExporter.Export(model, Session.FileName ?? ExampleName ?? "Reação");
                (text, warnings) = (r.Text, r.Warnings);
            }
            else if (physical)
            {
                var (connections, skipped) = PhysicalConnections.Of(model);
                // Barras com posição, as mesmas que vão ao Revit: detalhamento do Concreto (precisa do cálculo) ou armadura gravada.
                var set = CurrentResults();
                var bars = RevitRebars.AddTo(RevitExchange.Export(model).Package, model, set.HasResults ? new ResultDesignForces(set) : null, set);
                var r = IfcPhysicalExporter.Export(model,
                    s => CatalogOutlineSource.Instance.Find(s)?.Loops.Select(l => new SectionLoop(l.Points, l.IsHole)).ToList(),
                    Session.FileName ?? ExampleName ?? "Reação", connections, bars);
                (text, warnings) = (r.Text, skipped > 0 ? [.. r.Warnings, _l.Format("exchange.physical.skipped", skipped)] : r.Warnings);
            }
            else if (extension == "dxf")
            {
                (text, warnings) = (DxfModel.Export(model), Lost(_l["exchange.dxf.lost"], ExchangeLosses.Warning(model, ExchangeParts.None)));
            }
            else if (extension == RevitPackage.Extension)
            {
                var set = CurrentResults();
                var package = RevitRebars.AddTo(RevitJoints.AddTo(RevitExchange.Export(model).Package, model), model, set.HasResults ? new ResultDesignForces(set) : null, set);
                (text, warnings) = (package.ToJson(), package.Warnings);
            }
            else
            {
                (text, warnings) = (ModelCsv.Write(model), Lost(_l["exchange.csv.lost"], ExchangeLosses.Warning(model, ExchangeParts.Supports | ExchangeParts.Loads | ExchangeParts.Combinations | ExchangeParts.Plates | ExchangeParts.LoadPanels | ExchangeParts.Shells)));
            }

            await File.WriteAllTextAsync(path, text);
            Message = _l.Format("exchange.exported", Path.GetFileName(path), warnings.Count) +
                (warnings.Count > 0 ? " " + string.Join(" ", warnings.Take(3)) : "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            await Dialogs.ShowErrorAsync(_l["exchange.export.error"], e.Message);
        }
    }

    public void ExportPlans() => Track(ExportPlansAsync());

    /// <summary>Grava as plantas dos níveis em PDF, uma folha por nível, com o que a barra de status mostra (cargas, máscara…).</summary>
    public async Task ExportPlansAsync(string? path = null)
    {
        var name = Session.FileName ?? ExampleName ?? _l["title.untitled"];
        using var output = new MemoryStream();
        var plans = Services.PlanPdf.Write(Session.Document, Display, Path.GetFileNameWithoutExtension(name), output, _l);
        if (plans.Count == 0)
        {
            Message = _l["planPdf.none"];
            return;
        }

        path ??= await Files.PickExchangeSaveAsync(Path.GetFileNameWithoutExtension(name) + "-plantas", "pdf");
        if (path is null)
            return;
        try
        {
            await File.WriteAllBytesAsync(path, output.ToArray());
            Message = _l.Format("planPdf.done", Path.GetFileName(path), plans.Count, plans[0].Sheet.Name, plans[0].Sheet.Scale);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await Dialogs.ShowErrorAsync(_l["exchange.export.error"], e.Message);
        }
    }

    private static IReadOnlyList<string> Lost(string fields, string? parts) => parts is null ? [fields] : [parts, fields];
}
