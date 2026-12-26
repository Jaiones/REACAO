using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Uma das melhores variantes do estudo do galpão, como a tela mostra.</summary>
public sealed record ShedStudyRow(string Text, ShedOption Option);

// Estudo do galpão inteiro (fila do coordenador, 26/12): a partir do vão, comprimento, alturas e vento da tela, compara o
// módulo entre pórticos e a cobertura (alma cheia ou tesoura), cada variante com a troca pelo mais leve, e mostra as três
// de menor taxa de aço em que todas as barras atendem.
public sealed partial class GeneratorsViewModel
{
    /// <summary>Velocidade básica do vento do estudo (m/s), NBR 6123:2023 com S1 = 1, categoria II e Cpi 0,2/−0,3.</summary>
    [ObservableProperty] private string _studyV0Text = "30";

    [ObservableProperty] private string _studyStatus = "";

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(StudyShedCommand))] private bool _isStudying;

    public ObservableCollection<ShedStudyRow> StudyRows { get; } = [];

    // Módulos tentados: o número de vãos que deixa cada módulo perto destes valores (m), sem repetir.
    private static readonly double[] StudyModules = [5, 6, 7, 8];

    /// <summary>Variantes do galpão da tela: módulos de 5 a 8 m e, quando a tela aceita, tesoura no lugar da alma cheia.</summary>
    internal IReadOnlyList<ShedCandidate> StudyCandidates(double v0)
    {
        var i = ShedInput!.Value;
        var length = i.Bays.Sum();
        var wind = new WindSettings { V0 = v0, Cpi = [0.2, -0.3] };
        var list = new List<ShedCandidate>();
        // A tesoura troca o banzo e a alma pelos padrões dela (OnShedTrussChanged); no fim a tela volta como estava.
        var (truss0, beam0, web0) = (ShedTruss, BeamSection, WebSection);
        try
        {
            foreach (var truss in new[] { false, true })
            {
                ShedTruss = truss;
                if (!CanGenerate)
                    continue; // a tela recusa a tesoura (ponte, mezanino, mais de 2 naves, altura)
                foreach (var n in StudyModules.Select(s => Math.Max(2, (int)Math.Round(length / s))).Distinct())
                {
                    var module = length / n;
                    // Terça biapoiada de mais de 6,5 m com 2 linhas de correntes, como na varredura do gerador.
                    var shed = ShedCommand(Enumerable.Repeat(module, n).ToList(), sagRods: Math.Max(i.SagRods, module > 6.5 ? 2 : 1));
                    var empty = ModelDocument.Empty();
                    var doc = RoofLiveLoad(empty, shed.Apply(empty), out _);
                    var generated = WindCaseGenerator.Generate(ModelBridge.ToModel(doc with { Wind = wind }));
                    doc = WindEdits.ApplyGenerated(wind, generated.Cases.Select(c => c.Case).ToList()).Apply(doc);
                    // As combinações da NBR 8681 que o Calcular geraria.
                    var (entries, _, failed) = CombinationEdits.Nbr8681(doc);
                    if (!failed && entries.Count > 0)
                        doc = PropertyEdits.ReplaceGenerated(entries).Apply(doc);
                    var label = L.Format(truss ? "gen.study.truss" : "gen.study.web", n, module.ToString("0.##", L.Culture));
                    list.Add(new ShedCandidate(label, doc, i.Span * i.Naves * length));
                }
            }
        }
        finally
        {
            ShedTruss = truss0;
            (BeamSection, WebSection) = (beam0, web0);
        }

        return list;
    }

    private bool CanStudy() => IsShed && !IsStudying;

    [RelayCommand(CanExecute = nameof(CanStudy))]
    private async Task StudyShed()
    {
        StudyRows.Clear();
        if (!CanGenerate || Num(StudyV0Text) is not (> 0 and var v0))
        {
            StudyStatus = CanGenerate ? L["gen.study.v0"] : Summary;
            return;
        }

        IsStudying = true;
        try
        {
            var candidates = StudyCandidates(v0);
            var progress = new Progress<string>(label => StudyStatus = L.Format("gen.study.running", label));
            var best = await Task.Run(() => ShedStudy.Run(candidates, progress: progress));
            foreach (var o in best)
                StudyRows.Add(new ShedStudyRow(L.Format("gen.study.row", o.Label, o.Rate.ToString("0.0", L.Culture), o.Mass.ToString("0", L.Culture), o.BracingMass.ToString("0", L.Culture), o.ConnectionMass.ToString("0", L.Culture)), o));
            StudyStatus = best.Count == 0 ? L["gen.study.none"] : L.Format("gen.study.done", candidates.Count);
        }
        finally
        {
            IsStudying = false;
        }
    }

    /// <summary>Põe a variante escolhida num projeto vazio: um passo do desfazer.</summary>
    [RelayCommand]
    private void UseStudyRow(ShedStudyRow? row)
    {
        if (row is null)
            return;
        var used = false;
        // shortcut: só num projeto vazio (os números das barras da troca são os do galpão gerado sozinho); juntar a um modelo
        // existente pede renumerar a proposta.
        _execute(new EditCommand("gen.study.use", d =>
        {
            if (d.Members.Count > 0 || d.Nodes.Count > 0)
                return d;
            used = true;
            return row.Option.Document;
        }));
        (Message, MessageIsError) = used ? (L.Format("gen.study.used", row.Option.Label), false) : (L["gen.study.notEmpty"], true);
    }
}
