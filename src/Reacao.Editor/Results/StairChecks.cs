using Reacao.Catalogs;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Stairs;
using Reacao.Core.Model;

namespace Reacao.Editor.Results;

/// <summary>Lance de escada do modelo verificado: flexão e cortante (ELU) e flecha e fissura (ELS) com a armadura pedida; ou o erro.</summary>
public sealed record StairCheck(StairRun Stair, StairFlight? Flight, StairService? Service, string? Error)
{
    public bool Ok => Flight is { ShearOk: true, Main.ExceedsMaximum: false } && Service is { Ok: true };
}

/// <summary>Escadas do modelo pelo cálculo da calculadora (<see cref="Stair"/>), por metro de largura.</summary>
public static class StairChecks
{
    /// <summary>Trechos do vão, na horizontal.</summary>
    public static IReadOnlyList<StairSegment> Segments(StairRun s)
    {
        var list = new List<StairSegment>();
        if (s.StartLanding > 0)
            list.Add(StairSegment.Landing(s.StartLanding));
        list.Add(new StairSegment(s.Flight, s.Riser, s.Tread));
        if (s.EndLanding > 0)
            list.Add(StairSegment.Landing(s.EndLanding));
        return list;
    }

    public static IReadOnlyList<StairCheck> Run(StructuralModel model) => model.Stairs.Select(Check).ToList();

    public static StairCheck Check(StairRun s)
    {
        try
        {
            var concrete = new ConcreteDesignParameters(s.Fck);
            var segments = Segments(s);
            var r = Stair.Design(segments, s.Thickness, s.Finish, s.Live, concrete);
            return new(s, r, Stair.Service(segments, s.Thickness, s.Finish, s.Live, concrete,
                Reacao.Catalogs.Materials.Concrete.FromFck(s.Fck).ToCoreMaterial().ElasticModulus, r.Main.As, s.BarDiameter), null);
        }
        catch (ArgumentException e)
        {
            return new(s, null, null, e.Message);
        }
    }
}
