using System.Text.RegularExpressions;

namespace ASO_ADMINIS.Desktop.Services;

public static partial class IdentificacionCliente
{
    [GeneratedRegex("^PAS[- :]+([A-Z0-9]{1,30})$", RegexOptions.CultureInvariant)]
    private static partial Regex PatronPasaporte();

    [GeneratedRegex("^C[- ]?([0-9]{8})[- ]?([0-9])$", RegexOptions.CultureInvariant)]
    private static partial Regex PatronComunal();

    public static string? Normalizar(string? entrada)
    {
        var texto = entrada?.Trim().ToUpperInvariant() ?? string.Empty;
        var pasaporte = PatronPasaporte().Match(texto);
        if (pasaporte.Success)
            return $"PAS-{pasaporte.Groups[1].Value}";

        var comunal = PatronComunal().Match(texto);
        return comunal.Success ? $"C-{comunal.Groups[1].Value}-{comunal.Groups[2].Value}" : Rif.Normalizar(texto);
    }

    public static bool EsPasaporte(string? valor) => Normalizar(valor)?.StartsWith("PAS-", StringComparison.Ordinal) == true;
    public static bool EsRif(string? valor) => Rif.EsRifValido(valor) || Normalizar(valor)?.StartsWith("C-", StringComparison.Ordinal) == true;

    public static string? Error(string? valor) => EsPasaporte(valor) || EsRif(valor) || Rif.EsCedula(valor)
        ? null
        : Rif.Normalizar(valor) is not null ? Rif.Error(valor)
        : "Indique un RIF, una cédula o un pasaporte (por ejemplo, PAS-00AB123).";

    public static string TipoTexto(string? valor) => EsPasaporte(valor) ? "Pasaporte"
        : Rif.EsCedula(valor) ? "Cédula" : "RIF";
}
