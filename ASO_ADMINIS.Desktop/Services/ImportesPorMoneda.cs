using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services;

public sealed record ImporteMoneda(string Moneda, decimal Importe);

public static class ImportesPorMoneda
{
    public const string SinConfirmar = "Sin moneda confirmada";

    public static string Normalizar(string? moneda) => moneda?.Trim().ToUpperInvariant() switch
    {
        "BS" or "BS." or "VES" or "BOLIVARES" or "BOLÍVARES" => "Bs",
        "USD" or "US$" or "$" or "DOLARES" or "DÓLARES" => "US$",
        null or "" => SinConfirmar,
        var otra => otra
    };

    public static MonedaGasto? Reconocer(string? moneda) => Normalizar(moneda) switch
    {
        "Bs" => MonedaGasto.Bs,
        "US$" => MonedaGasto.Usd,
        _ => null
    };

    public static IReadOnlyList<ImporteMoneda> Agrupar(IEnumerable<ImporteMoneda> importes) =>
        importes.GroupBy(i => i.Moneda).OrderBy(g => g.Key)
            .Select(g => new ImporteMoneda(g.Key, g.Sum(i => i.Importe))).ToList();

    public static decimal? EquivalenteBs(IReadOnlyList<ImporteMoneda> importes, TasaCambio? tasa)
    {
        decimal total = 0;
        foreach (var importe in importes.Where(i => i.Importe != 0m))
        {
            switch (importe.Moneda)
            {
                case "Bs": total += importe.Importe; break;
                case "US$" when tasa is { Valor: > 0m }: total += importe.Importe * tasa.Valor; break;
                default: return null;
            }
        }
        return CalculoFiscal.Redondear(total);
    }

    public static string Texto(IReadOnlyList<ImporteMoneda> importes) => importes.Count == 0
        ? "—" : string.Join(" · ", importes.Select(i => $"{i.Moneda} {i.Importe:N2}"));

    public static string ReferenciaTexto(IReadOnlyList<ImporteMoneda> importes, TasaCambio? tasa) =>
        importes.Any(i => i.Moneda == "US$" && i.Importe != 0m) && tasa is not null &&
        EquivalenteBs(importes, tasa) is { } equivalente
            ? $" ≈ Bs {equivalente:N2} · BCV {tasa.Valor:N4} del {tasa.Fecha:dd/MM/yyyy}" : "";

    public static TasaCambio? Vigente(IEnumerable<TasaCambio> tasas, DateTime fecha) =>
        tasas.Where(t => t.Valor > 0m && t.Fecha.Date <= fecha.Date)
            .OrderByDescending(t => t.Fecha).ThenByDescending(t => t.Id).FirstOrDefault();
}
