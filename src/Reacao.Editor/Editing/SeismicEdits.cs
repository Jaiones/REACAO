using Reacao.Core.Model;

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
}
