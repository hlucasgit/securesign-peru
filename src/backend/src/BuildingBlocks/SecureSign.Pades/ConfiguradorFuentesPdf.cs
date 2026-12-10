using PdfSharp.Fonts;

namespace SecureSign.Pades;

/// <summary>
/// Resolvedor mínimo de fuentes TrueType del sistema para PDFsharp 6.x Core
/// (sin GDI+/WPF ni dependencias de terceros como ImageSharp). Funciona tanto
/// en Windows (<c>%WINDIR%\Fonts</c>) como en Linux/contenedores Docker
/// (<c>/usr/share/fonts</c>, p. ej. <c>fonts-liberation</c> o <c>fonts-dejavu</c>).
/// </summary>
public static class ConfiguradorFuentesPdf
{
    private static readonly object Candado = new();
    private static bool _inicializado;

    public static void AsegurarResolvedor()
    {
        if (_inicializado)
            return;

        lock (Candado)
        {
            if (_inicializado)
                return;

            if (GlobalFontSettings.FontResolver is null)
            {
                GlobalFontSettings.FontResolver = new ResolvedorFuentesSistema();
            }

            _inicializado = true;
        }
    }

    private sealed class ResolvedorFuentesSistema : IFontResolver
    {
        private const string ClaveRegular = "securesign-sans-regular";
        private const string ClaveBold = "securesign-sans-bold";

        private static readonly Lazy<byte[]> BytesRegular = new(() => CargarFuente(bold: false));
        private static readonly Lazy<byte[]> BytesBold = new(() => CargarFuente(bold: true));

        public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
        {
            // Para el estampado visual (y pruebas) basta una fuente sans-serif
            // legible disponible en el sistema operativo; si se pide cursiva se
            // simula para no depender de variantes adicionales en el contenedor.
            return new FontResolverInfo(bold ? ClaveBold : ClaveRegular, mustSimulateBold: false, mustSimulateItalic: italic);
        }

        public byte[]? GetFont(string faceName) =>
            faceName == ClaveBold ? BytesBold.Value : BytesRegular.Value;

        private static byte[] CargarFuente(bool bold)
        {
            var candidatos = new List<string>();

            if (OperatingSystem.IsWindows())
            {
                string dirFuentes = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                if (!string.IsNullOrWhiteSpace(dirFuentes))
                {
                    if (bold)
                    {
                        candidatos.Add(Path.Combine(dirFuentes, "arialbd.ttf"));
                        candidatos.Add(Path.Combine(dirFuentes, "segoeuib.ttf"));
                        candidatos.Add(Path.Combine(dirFuentes, "calibrib.ttf"));
                        candidatos.Add(Path.Combine(dirFuentes, "tahomabd.ttf"));
                    }

                    candidatos.Add(Path.Combine(dirFuentes, "arial.ttf"));
                    candidatos.Add(Path.Combine(dirFuentes, "segoeui.ttf"));
                    candidatos.Add(Path.Combine(dirFuentes, "calibri.ttf"));
                    candidatos.Add(Path.Combine(dirFuentes, "tahoma.ttf"));
                }
            }
            else
            {
                if (bold)
                {
                    candidatos.Add("/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf");
                    candidatos.Add("/usr/share/fonts/truetype/liberation2/LiberationSans-Bold.ttf");
                    candidatos.Add("/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf");
                    candidatos.Add("/usr/share/fonts/truetype/freefont/FreeSansBold.ttf");
                }

                candidatos.Add("/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf");
                candidatos.Add("/usr/share/fonts/truetype/liberation2/LiberationSans-Regular.ttf");
                candidatos.Add("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf");
                candidatos.Add("/usr/share/fonts/truetype/freefont/FreeSans.ttf");
            }

            foreach (string ruta in candidatos)
            {
                if (File.Exists(ruta))
                    return File.ReadAllBytes(ruta);
            }

            // Respaldo: cualquier fuente TrueType disponible en el directorio del sistema.
            string? directorioBase = OperatingSystem.IsWindows()
                ? Environment.GetFolderPath(Environment.SpecialFolder.Fonts)
                : "/usr/share/fonts";

            if (!string.IsNullOrWhiteSpace(directorioBase) && Directory.Exists(directorioBase))
            {
                string? primeraTtf = Directory
                    .EnumerateFiles(directorioBase, "*.ttf", SearchOption.AllDirectories)
                    .FirstOrDefault();

                if (primeraTtf is not null)
                    return File.ReadAllBytes(primeraTtf);
            }

            throw new InvalidOperationException(
                "No se encontró ninguna fuente TrueType (.ttf) en el sistema para el estampado PDF (en contenedores Linux instale fonts-liberation o fonts-dejavu-core).");
        }
    }
}
