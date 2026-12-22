using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>Edições dos casos sísmicos por espectro de resposta (7.2d; formato 16, ADR 0240).</summary>
public static class SeismicEdits
{
    /// <summary>Grava o caso: troca o de mesmo nome ou acrescenta no fim.</summary>
    public static EditCommand Put(SeismicCase c) =>
        new("edit.setSeismicCase", d =>
        {
            var i = d.SeismicCases.FindIndex(s => s.Name == c.Name);
            return d with { SeismicCases = i < 0 ? d.SeismicCases.Add(c) : d.SeismicCases.SetItem(i, c) };
        }, c.Name);

    /// <summary>Apaga o caso pelo nome (nada muda se não existir).</summary>
    public static EditCommand Remove(string name) =>
        new("edit.removeSeismicCase", d => d with { SeismicCases = d.SeismicCases.RemoveAll(s => s.Name == name) }, name);

    /// <summary>
    /// Grava os casos das forças horizontais equivalentes (7.2b) num passo do desfazer: caso com o mesmo nome troca as
    /// cargas, a natureza e a descrição e guarda a chave (as combinações que o usam continuam valendo); os outros entram no fim.
    /// </summary>
    public static EditCommand PutForceCases(IReadOnlyList<LoadCase> cases, string description = "edit.seismicForceCases") =>
        new(description, d =>
        {
            foreach (var lc in cases)
            {
                var i = d.LoadCases.FindIndex(c => c.Name == lc.Name);
                d = i >= 0
                    ? d with
                    {
                        LoadCases = d.LoadCases.SetItem(i, d.LoadCases[i] with
                        {
                            Nature = lc.Nature, Description = lc.Description, Loads = ModelBridge.LoadsOf(lc),
                        }),
                    }
                    : d with
                    {
                        LoadCases = d.LoadCases.Add(new LoadCaseEntry(d.NextLoadCaseKey, lc.Name, false, 1.0, ModelBridge.LoadsOf(lc))
                            { Nature = lc.Nature, Description = lc.Description }),
                        NextLoadCaseKey = d.NextLoadCaseKey + 1,
                    };
            }

            return d;
        }, cases.Count);
}
