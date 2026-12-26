using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Furos na alma no inspetor da barra (formato 47, ADR 0271), uma barra por vez: acrescentar, editar posição, forma,
/// medidas e excentricidade, e tirar. A conferência das medidas é a do registro (<see cref="MemberWebOpening.Problem"/>).
/// O furo não muda a análise; a verificação marca a barra com FURO_NA_ALMA_NAO_VERIFICADO enquanto a norma não o confere.
/// </summary>
public sealed partial class PropertiesPaneViewModel
{
    private static EditCommand SetWebOpenings(int member, IReadOnlyList<MemberWebOpening> openings) => new("edit.setWebOpenings",
        d => d with { Members = d.Members.SetItem(member, d.Members[member].WithWebOpenings(openings)) }, member);

    private void AddWebOpeningFields(Member m, double length)
    {
        var c = _l.Culture;
        var id = m.Id;
        var list = m.WebOpenings;
        // Só barra de pórtico (viga, pilar) ou que já tem furo: diagonais, tirantes e treliças não ganham o grupo.
        if (list.Count == 0 && MemberKinds.KindOf(m) != MemberKind.Frame)
            return;
        Fields.Add(new HeaderField(_l.Format("webOpening.header", list.Count)));
        if (list.Count > 0)
            Fields.Add(new ReadOnlyField("", _l["webOpening.notChecked"]));

        // Grava a lista com o furo i trocado, se o registro aceitar as medidas; senão devolve o problema.
        string? Replace(int i, MemberWebOpening o)
        {
            if (o.Problem(length, m.Section.Bounds) is { } problem)
                return problem;
            var next = list.ToList();
            next[i] = o;
            return Run(SetWebOpenings(id, next)) ? null : _l["properties.error.number"];
        }

        string Mm(double v) => (v * 1000).ToString("0.#", c);
        for (var i = 0; i < list.Count; i++)
        {
            var index = i;
            var o = list[i];
            Fields.Add(new ActionField(_l.Format("webOpening.item", i + 1),
                o.Shape == WebOpeningShape.Circle ? _l.Format("webOpening.circle", Mm(o.Width)) : _l.Format("webOpening.rect", Mm(o.Width), Mm(o.Height)),
                _l["webOpening.remove"], () => Run(SetWebOpenings(id, [.. list.Where((_, k) => k != index)]))));
            Fields.Add(new TextField(_l["webOpening.position"], o.Position.ToString("0.###", c), "", text =>
                Number(text, out var v) ?? Replace(index, o with { Position = v }), "m"));
            Fields.Add(new ChoiceField(_l["webOpening.shape"],
                [new(_l["webOpening.shape.Circle"], WebOpeningShape.Circle), new(_l["webOpening.shape.Rectangle"], WebOpeningShape.Rectangle)],
                o.Shape, v =>
                {
                    var shape = (WebOpeningShape)v;
                    if (shape != o.Shape) // redondo = largura e altura iguais, sem raio
                        Replace(index, shape == WebOpeningShape.Circle ? o with { Shape = shape, Height = o.Width, CornerRadius = 0 } : o with { Shape = shape });
                }));
            Fields.Add(new TextField(_l[o.Shape == WebOpeningShape.Circle ? "webOpening.diameter" : "webOpening.width"], Mm(o.Width), "", text =>
                Number(text, out var v) ?? Replace(index, o.Shape == WebOpeningShape.Circle ? o with { Width = v / 1000, Height = v / 1000 } : o with { Width = v / 1000 }), "mm"));
            if (o.Shape == WebOpeningShape.Rectangle)
            {
                Fields.Add(new TextField(_l["webOpening.height"], Mm(o.Height), "", text => Number(text, out var v) ?? Replace(index, o with { Height = v / 1000 }), "mm"));
                Fields.Add(new TextField(_l["webOpening.corner"], Mm(o.CornerRadius), "", text => Number(text, out var v) ?? Replace(index, o with { CornerRadius = v / 1000 }), "mm"));
            }

            Fields.Add(new TextField(_l["webOpening.offset"], Mm(o.Offset), "", text => Number(text, out var v) ?? Replace(index, o with { Offset = v / 1000 }), "mm"));
        }

        // Novo furo: redondo no meio do vão livre de outro furo, com um terço da altura da seção (100 mm sem as cotas).
        Fields.Add(new ActionField("", "", _l["webOpening.add"], () =>
        {
            var h = m.Section.Bounds is { } b ? b.ZMax - b.ZMin : 0.3;
            var d = Math.Max(0.02, Math.Round(h / 3 / 0.01) * 0.01);
            var x = Enumerable.Range(1, 9).Select(k => length * k / 10).Prepend(length / 2)
                .FirstOrDefault(p => list.All(q => Math.Abs(q.Position - p) > (q.Width + d) / 2 + 0.05), length / 2);
            var o = new MemberWebOpening(Math.Round(x, 3), 0, d, d, WebOpeningShape.Circle);
            if (o.Problem(length, m.Section.Bounds) is null)
                Run(SetWebOpenings(id, [.. list, o]));
        }));
    }
}
