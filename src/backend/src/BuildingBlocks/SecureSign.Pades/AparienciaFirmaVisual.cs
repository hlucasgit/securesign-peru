using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using PdfSharp.Pdf;

namespace SecureSign.Pades;

/// <summary>
/// Configuración del sello visual embebido directamente dentro del widget
/// <c>/Sig</c> de una firma PAdES (ISO 32000-1 §12.5.5, Appearance Stream
/// <c>/AP &lt;&lt; /N ... &gt;&gt;</c>). Las coordenadas están normalizadas
/// en <c>[0..1]</c> con origen en la esquina SUPERIOR IZQUIERDA (mismo sistema
/// que el visor web <c>firma-web</c>) y se convierten a coordenadas PDF
/// nativas (origen inferior izquierdo) usando el tamaño real de la página.
/// </summary>
public sealed record AparienciaFirmaVisual(
    int NumeroPagina,
    double X,
    double Y,
    double Ancho,
    double Alto,
    string? Razon = null,
    string? Ubicacion = null,
    string? NumeroDocumento = null,
    string? CodigoVerificacion = null,
    byte[]? ImagenIzquierdaBytes = null);

/// <summary>
/// Construye el Form XObject de apariencia (<c>/AP /N</c>) y, cuando el
/// integrador o usuario provee una imagen PNG o JPEG, el Image XObject
/// (<c>/Im1</c> + <c>/SMask</c> opcional para transparencia PNG) ubicado al
/// lado izquierdo con los datos del firmante a la derecha.
///
/// 100 % código administrado sin dependencias externas (funciona igual en
/// Windows y Linux/Docker, sin ImageSharp ni GDI+).
/// </summary>
internal static class ConstructorAparienciaFirmaPdf
{
    private static readonly Encoding WinAnsi = Encoding.Latin1;

    internal sealed record RectanguloPdf(double Llx, double Lly, double Urx, double Ury)
    {
        public double Ancho => Urx - Llx;
        public double Alto => Ury - Lly;
    }

    internal sealed record ImagenPdfDecodificada(
        int Ancho,
        int Alto,
        string ColorSpace,
        string Filter,
        byte[] DatosColor,
        byte[]? DatosMascaraAlfa);

    internal sealed record ArtefactosApariencia(
        RectanguloPdf Rectangulo,
        byte[] StreamContenidoAp,
        ImagenPdfDecodificada? Imagen);

    internal static RectanguloPdf CalcularRectangulo(
        double mediaBoxX0, double mediaBoxY0, double mediaBoxX1, double mediaBoxY1,
        AparienciaFirmaVisual apariencia)
    {
        double anchoPagina = Math.Max(1.0, mediaBoxX1 - mediaBoxX0);
        double altoPagina = Math.Max(1.0, mediaBoxY1 - mediaBoxY0);

        double anchoNorm = Math.Clamp(apariencia.Ancho, 0.05, 0.95);
        double altoNorm = Math.Clamp(apariencia.Alto, 0.03, 0.50);
        double xNorm = Math.Clamp(apariencia.X, 0.0, 1.0 - anchoNorm);
        double yNorm = Math.Clamp(apariencia.Y, 0.0, 1.0 - altoNorm);

        double wPts = anchoNorm * anchoPagina;
        double hPts = altoNorm * altoPagina;
        double llx = mediaBoxX0 + xNorm * anchoPagina;
        double ury = mediaBoxY1 - yNorm * altoPagina;
        double lly = ury - hPts;
        double urx = llx + wPts;

        return new RectanguloPdf(llx, lly, urx, ury);
    }

    internal static ArtefactosApariencia Construir(
        RectanguloPdf rect,
        string nombreFirmante,
        string razonPorDefecto,
        DateTimeOffset momento,
        AparienciaFirmaVisual apariencia)
    {
        ImagenPdfDecodificada? imagen = null;
        if (apariencia.ImagenIzquierdaBytes is { Length: > 8 } imgBytes)
        {
            try { imagen = DecodificarImagen(imgBytes); }
            catch { imagen = null; } // Si la imagen está corrupta o en formato no soportado, no aborta la firma PAdES.
        }

        double w = rect.Ancho;
        double h = rect.Alto;
        double pad = Math.Clamp(h * 0.07, 2.0, 4.0);

        var sb = new StringBuilder();
        sb.AppendLine("q");
        // Marco limpio y fino (azul institucional, interior transparente para respetar membretes).
        sb.AppendLine("0.106 0.212 0.365 RG");
        sb.AppendLine("0.6 w");
        sb.AppendLine($"{F(0.3)} {F(0.3)} {F(w - 0.6)} {F(h - 0.6)} re S");

        double textX = pad;
        if (imagen is not null)
        {
            // Columna izquierda proporcional al ancho y alto configurados del sello.
            double slotMaxW = Math.Min(h - 2 * pad, w * 0.30);
            double slotMaxH = Math.Max(4.0, h - 2 * pad);
            if (slotMaxW >= 6.0 && slotMaxH >= 6.0)
            {
                double escala = Math.Min(slotMaxW / imagen.Ancho, slotMaxH / imagen.Alto);
                double drawW = imagen.Ancho * escala;
                double drawH = imagen.Alto * escala;
                double imgX = pad + (slotMaxW - drawW) / 2.0;
                double imgY = (h - drawH) / 2.0;

                sb.AppendLine("q");
                sb.AppendLine($"{F(drawW)} 0 0 {F(drawH)} {F(imgX)} {F(imgY)} cm");
                sb.AppendLine("/Im1 Do");
                sb.AppendLine("Q");

                textX = pad + slotMaxW + pad * 1.3;
            }
        }

        double textW = Math.Max(12.0, w - textX - pad);
        double textH = Math.Max(8.0, h - 2 * pad);

        string razonEfectiva = !string.IsNullOrWhiteSpace(apariencia.Razon) ? apariencia.Razon.Trim() : razonPorDefecto;
        DateTimeOffset momentoPeru = momento.ToOffset(TimeSpan.FromHours(-5));

        var lineas = new List<(string Texto, bool Negrita)>();
        lineas.Add(("Firmado digitalmente por:", false));

        // Ajuste preliminar del tamaño de fuente para decidir si el nombre requiere 2 líneas.
        double tamanoBase = Math.Clamp(textH / 6.6, 3.8, 8.2);
        int maxCaracteresNombre = Math.Max(14, (int)Math.Floor(textW / (tamanoBase * 0.56)));
        foreach (string trozo in DividirEnLineas(nombreFirmante.Trim(), maxCaracteresNombre, maxLineas: 2))
            lineas.Add((trozo, true));

        if (!string.IsNullOrWhiteSpace(apariencia.NumeroDocumento))
            lineas.Add((apariencia.NumeroDocumento.Trim(), false));

        if (!string.IsNullOrWhiteSpace(razonEfectiva))
            lineas.Add((Truncar(razonEfectiva, Math.Max(18, maxCaracteresNombre + 6)), false));

        lineas.Add(($"Fecha: {momentoPeru:dd/MM/yyyy HH:mm:ss} -05:00", false));

        if (!string.IsNullOrWhiteSpace(apariencia.CodigoVerificacion) && h >= 54.0)
            lineas.Add(($"Verificar: {apariencia.CodigoVerificacion.Trim()}", false));

        double leadingRatio = 1.28;
        double fontSizePorAlto = textH / (lineas.Count * leadingRatio);
        double maxChars = lineas.Max(l => l.Texto.Length);
        double fontSizePorAncho = maxChars > 0 ? textW / (maxChars * 0.55) : 8.0;
        double fontSize = Math.Clamp(Math.Min(fontSizePorAlto, fontSizePorAncho), 3.4, 8.5);
        double lineStep = fontSize * leadingRatio;

        double bloqueAlto = lineas.Count * lineStep;
        double yInicio = h - ((h - bloqueAlto) / 2.0) - fontSize * 0.85;

        sb.AppendLine("0.08 0.14 0.24 rg");
        sb.AppendLine("BT");
        for (int i = 0; i < lineas.Count; i++)
        {
            var (textoLinea, negrita) = lineas[i];
            double yLinea = yInicio - i * lineStep;
            string fuente = negrita ? "/F2" : "/F1";
            sb.AppendLine($"{fuente} {F(fontSize)} Tf");
            sb.AppendLine($"1 0 0 1 {F(textX)} {F(yLinea)} Tm");
            sb.AppendLine($"({EscaparWinAnsi(textoLinea)}) Tj");
        }
        sb.AppendLine("ET");
        sb.AppendLine("Q");

        byte[] bytesAp = WinAnsi.GetBytes(sb.ToString());
        return new ArtefactosApariencia(rect, bytesAp, imagen);
    }

    /// <summary>
    /// Crea los objetos de apariencia (Form XObject + opcionales Image/SMask) en un <see cref="PdfDocument"/>
    /// de PDFsharp (primera firma) y devuelve la lista de objetos agregados + el diccionario Form XObject listo para <c>/AP /N</c>.
    /// </summary>
    internal static (PdfDictionary FormAp, List<PdfDictionary> ObjetosAgregados) AgregarEnDocumentoPdfSharp(
        PdfDocument documento,
        ArtefactosApariencia artefactos)
    {
        var agregados = new List<PdfDictionary>();

        var fuenteRegular = new PdfDictionary(documento);
        documento.Internals.AddObject(fuenteRegular);
        fuenteRegular.Elements.SetName("/Type", "/Font");
        fuenteRegular.Elements.SetName("/Subtype", "/Type1");
        fuenteRegular.Elements.SetName("/BaseFont", "/Helvetica");
        fuenteRegular.Elements.SetName("/Encoding", "/WinAnsiEncoding");
        agregados.Add(fuenteRegular);

        var fuenteBold = new PdfDictionary(documento);
        documento.Internals.AddObject(fuenteBold);
        fuenteBold.Elements.SetName("/Type", "/Font");
        fuenteBold.Elements.SetName("/Subtype", "/Type1");
        fuenteBold.Elements.SetName("/BaseFont", "/Helvetica-Bold");
        fuenteBold.Elements.SetName("/Encoding", "/WinAnsiEncoding");
        agregados.Add(fuenteBold);

        var recursos = new PdfDictionary(documento);
        var dictFuentes = new PdfDictionary(documento);
        dictFuentes.Elements.SetReference("/F1", fuenteRegular);
        dictFuentes.Elements.SetReference("/F2", fuenteBold);
        recursos.Elements["/Font"] = dictFuentes;

        if (artefactos.Imagen is { } img)
        {
            PdfDictionary? smask = null;
            if (img.DatosMascaraAlfa is { Length: > 0 } alfa)
            {
                smask = new PdfDictionary(documento);
                documento.Internals.AddObject(smask);
                smask.Elements.SetName("/Type", "/XObject");
                smask.Elements.SetName("/Subtype", "/Image");
                smask.Elements.SetInteger("/Width", img.Ancho);
                smask.Elements.SetInteger("/Height", img.Alto);
                smask.Elements.SetName("/ColorSpace", "/DeviceGray");
                smask.Elements.SetInteger("/BitsPerComponent", 8);
                smask.Elements.SetName("/Filter", "/FlateDecode");
                smask.CreateStream(alfa);
                agregados.Add(smask);
            }

            var imgDict = new PdfDictionary(documento);
            documento.Internals.AddObject(imgDict);
            imgDict.Elements.SetName("/Type", "/XObject");
            imgDict.Elements.SetName("/Subtype", "/Image");
            imgDict.Elements.SetInteger("/Width", img.Ancho);
            imgDict.Elements.SetInteger("/Height", img.Alto);
            imgDict.Elements.SetName("/ColorSpace", img.ColorSpace);
            imgDict.Elements.SetInteger("/BitsPerComponent", 8);
            imgDict.Elements.SetName("/Filter", img.Filter);
            if (smask is not null)
                imgDict.Elements.SetReference("/SMask", smask);
            imgDict.CreateStream(img.DatosColor);
            agregados.Add(imgDict);

            var dictXObj = new PdfDictionary(documento);
            dictXObj.Elements.SetReference("/Im1", imgDict);
            recursos.Elements["/XObject"] = dictXObj;
        }

        var formAp = new PdfDictionary(documento);
        documento.Internals.AddObject(formAp);
        formAp.Elements.SetName("/Type", "/XObject");
        formAp.Elements.SetName("/Subtype", "/Form");
        formAp.Elements.SetInteger("/FormType", 1);
        formAp.Elements["/BBox"] = new PdfLiteral($"[0 0 {F(artefactos.Rectangulo.Ancho)} {F(artefactos.Rectangulo.Alto)}]");
        formAp.Elements["/Resources"] = recursos;
        formAp.CreateStream(artefactos.StreamContenidoAp);
        agregados.Add(formAp);

        return (formAp, agregados);
    }

    /// <summary>
    /// Construye los mismos objetos de apariencia en texto/Latin1 PDF para la
    /// ruta incremental propia (<c>PrepararConLectorPropio</c>, 2ª firma en adelante).
    /// </summary>
    internal static (int NumFormAp, int SiguienteNumLibre, List<(int ObjNum, int Gen, byte[] Bytes)> Objetos) ConstruirObjetosRaw(
        int primerNumObj,
        ArtefactosApariencia artefactos)
    {
        var objetos = new List<(int ObjNum, int Gen, byte[] Bytes)>();
        int num = primerNumObj;

        int numF1 = num++;
        objetos.Add((numF1, 0, Encoding.ASCII.GetBytes(
            $"{numF1} 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>\nendobj")));

        int numF2 = num++;
        objetos.Add((numF2, 0, Encoding.ASCII.GetBytes(
            $"{numF2} 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>\nendobj")));

        string xobjRecurso = "";
        if (artefactos.Imagen is { } img)
        {
            string smaskRef = "";
            if (img.DatosMascaraAlfa is { Length: > 0 } alfa)
            {
                int numSmask = num++;
                string cabSmask =
                    $"{numSmask} 0 obj\n<< /Type /XObject /Subtype /Image /Width {img.Ancho} /Height {img.Alto} /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode /Length {alfa.Length} >>\nstream\n";
                objetos.Add((numSmask, 0, UnirStreamObjeto(cabSmask, alfa)));
                smaskRef = $" /SMask {numSmask} 0 R";
            }

            int numImg = num++;
            string cabImg =
                $"{numImg} 0 obj\n<< /Type /XObject /Subtype /Image /Width {img.Ancho} /Height {img.Alto} /ColorSpace {img.ColorSpace} /BitsPerComponent 8 /Filter {img.Filter}{smaskRef} /Length {img.DatosColor.Length} >>\nstream\n";
            objetos.Add((numImg, 0, UnirStreamObjeto(cabImg, img.DatosColor)));
            xobjRecurso = $" /XObject << /Im1 {numImg} 0 R >>";
        }

        int numForm = num++;
        byte[] apBytes = artefactos.StreamContenidoAp;
        string cabForm =
            $"{numForm} 0 obj\n<< /Type /XObject /Subtype /Form /FormType 1 /BBox [0 0 {F(artefactos.Rectangulo.Ancho)} {F(artefactos.Rectangulo.Alto)}] /Resources << /Font << /F1 {numF1} 0 R /F2 {numF2} 0 R >>{xobjRecurso} >> /Length {apBytes.Length} >>\nstream\n";
        objetos.Add((numForm, 0, UnirStreamObjeto(cabForm, apBytes)));

        return (numForm, num, objetos);
    }

    private static byte[] UnirStreamObjeto(string cabeceraAscii, byte[] cuerpo)
    {
        byte[] cab = Encoding.ASCII.GetBytes(cabeceraAscii);
        byte[] pie = Encoding.ASCII.GetBytes("\nendstream\nendobj");
        byte[] total = new byte[cab.Length + cuerpo.Length + pie.Length];
        Buffer.BlockCopy(cab, 0, total, 0, cab.Length);
        Buffer.BlockCopy(cuerpo, 0, total, cab.Length, cuerpo.Length);
        Buffer.BlockCopy(pie, 0, total, cab.Length + cuerpo.Length, pie.Length);
        return total;
    }

    // ---------- Decodificación nativa JPEG / PNG (cero dependencias externas) ----------

    internal static ImagenPdfDecodificada DecodificarImagen(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8)
            return DecodificarJpeg(bytes);

        if (bytes.Length >= 8 &&
            bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 &&
            bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
            return DecodificarPng(bytes);

        throw new NotSupportedException("Solo se admiten imágenes PNG o JPEG para el sello visual.");
    }

    private static ImagenPdfDecodificada DecodificarJpeg(byte[] bytes)
    {
        int i = 2;
        while (i + 4 < bytes.Length)
        {
            if (bytes[i] != 0xFF) { i++; continue; }
            while (i < bytes.Length && bytes[i] == 0xFF) i++;
            if (i >= bytes.Length) break;
            byte marker = bytes[i++];
            if (marker == 0xD8 || marker == 0xD9 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
                continue;
            if (i + 2 > bytes.Length) break;
            int len = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(i, 2));
            if (len < 2 || i + len > bytes.Length) break;

            // SOF0 (Baseline), SOF1 (Extended), SOF2 (Progressive)
            if (marker is 0xC0 or 0xC1 or 0xC2 && len >= 8)
            {
                int alto = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(i + 3, 2));
                int ancho = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(i + 5, 2));
                int componentes = bytes[i + 7];
                string cs = componentes == 1 ? "/DeviceGray" : componentes == 4 ? "/DeviceCMYK" : "/DeviceRGB";
                return new ImagenPdfDecodificada(ancho, alto, cs, "/DCTDecode", bytes, null);
            }
            i += len;
        }
        throw new InvalidDataException("No se encontró el encabezado SOF en el JPEG.");
    }

    private static ImagenPdfDecodificada DecodificarPng(byte[] bytes)
    {
        int ancho = 0, alto = 0, bitDepth = 0, colorType = 0;
        byte[]? paleta = null;
        byte[]? transparenciaPaleta = null;
        using var idat = new MemoryStream();

        int pos = 8;
        while (pos + 12 <= bytes.Length)
        {
            int len = (int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(pos, 4));
            string tipo = Encoding.ASCII.GetString(bytes, pos + 4, 4);
            int datosInicio = pos + 8;
            if (len < 0 || datosInicio + len + 4 > bytes.Length) break;

            if (tipo == "IHDR" && len >= 13)
            {
                ancho = (int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(datosInicio, 4));
                alto = (int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(datosInicio + 4, 4));
                bitDepth = bytes[datosInicio + 8];
                colorType = bytes[datosInicio + 9];
                byte interlace = bytes[datosInicio + 12];
                if (interlace != 0)
                    throw new NotSupportedException("PNG entrelazado (Adam7) no soportado; usa PNG estándar o JPEG.");
            }
            else if (tipo == "PLTE")
            {
                paleta = bytes.AsSpan(datosInicio, len).ToArray();
            }
            else if (tipo == "tRNS")
            {
                transparenciaPaleta = bytes.AsSpan(datosInicio, len).ToArray();
            }
            else if (tipo == "IDAT")
            {
                idat.Write(bytes, datosInicio, len);
            }
            else if (tipo == "IEND")
            {
                break;
            }

            pos = datosInicio + len + 4;
        }

        if (ancho <= 0 || alto <= 0 || bitDepth != 8)
            throw new NotSupportedException($"PNG no soportado (ancho={ancho}, alto={alto}, bitDepth={bitDepth}).");

        int bytesPorPixel = colorType switch
        {
            0 => 1, // Grayscale
            2 => 3, // RGB
            3 => 1, // Indexed palette
            4 => 2, // Grayscale + Alpha
            6 => 4, // RGBA
            _ => throw new NotSupportedException($"ColorType PNG {colorType} no soportado.")
        };

        idat.Position = 0;
        byte[] crudo;
        using (var zlib = new ZLibStream(idat, CompressionMode.Decompress))
        using (var ms = new MemoryStream())
        {
            zlib.CopyTo(ms);
            crudo = ms.ToArray();
        }

        int stride = ancho * bytesPorPixel;
        byte[] pixeles = new byte[alto * stride];
        for (int y = 0; y < alto; y++)
        {
            int filaIn = y * (stride + 1);
            if (filaIn >= crudo.Length) break;
            byte filtro = crudo[filaIn];
            int filaOut = y * stride;

            for (int x = 0; x < stride; x++)
            {
                byte raw = crudo[filaIn + 1 + x];
                byte a = x >= bytesPorPixel ? pixeles[filaOut + x - bytesPorPixel] : (byte)0;
                byte b = y > 0 ? pixeles[filaOut - stride + x] : (byte)0;
                byte c = (x >= bytesPorPixel && y > 0) ? pixeles[filaOut - stride + x - bytesPorPixel] : (byte)0;

                pixeles[filaOut + x] = filtro switch
                {
                    0 => raw,
                    1 => unchecked((byte)(raw + a)),
                    2 => unchecked((byte)(raw + b)),
                    3 => unchecked((byte)(raw + ((a + b) >> 1))),
                    4 => unchecked((byte)(raw + Paeth(a, b, c))),
                    _ => throw new InvalidDataException($"Filtro PNG desconocido: {filtro}")
                };
            }
        }

        byte[] rgb = new byte[ancho * alto * 3];
        byte[]? alfa = (colorType is 4 or 6 || (colorType == 3 && transparenciaPaleta is not null))
            ? new byte[ancho * alto]
            : null;
        bool tieneTransparenciaReal = false;

        for (int i = 0; i < ancho * alto; i++)
        {
            switch (colorType)
            {
                case 0:
                    rgb[i * 3] = rgb[i * 3 + 1] = rgb[i * 3 + 2] = pixeles[i];
                    break;
                case 2:
                    rgb[i * 3] = pixeles[i * 3];
                    rgb[i * 3 + 1] = pixeles[i * 3 + 1];
                    rgb[i * 3 + 2] = pixeles[i * 3 + 2];
                    break;
                case 3:
                    int idx = pixeles[i];
                    if (paleta is not null && idx * 3 + 2 < paleta.Length)
                    {
                        rgb[i * 3] = paleta[idx * 3];
                        rgb[i * 3 + 1] = paleta[idx * 3 + 1];
                        rgb[i * 3 + 2] = paleta[idx * 3 + 2];
                    }
                    if (alfa is not null)
                    {
                        byte al = (transparenciaPaleta is not null && idx < transparenciaPaleta.Length) ? transparenciaPaleta[idx] : (byte)255;
                        alfa[i] = al;
                        if (al < 255) tieneTransparenciaReal = true;
                    }
                    break;
                case 4:
                    rgb[i * 3] = rgb[i * 3 + 1] = rgb[i * 3 + 2] = pixeles[i * 2];
                    alfa![i] = pixeles[i * 2 + 1];
                    if (alfa[i] < 255) tieneTransparenciaReal = true;
                    break;
                case 6:
                    rgb[i * 3] = pixeles[i * 4];
                    rgb[i * 3 + 1] = pixeles[i * 4 + 1];
                    rgb[i * 3 + 2] = pixeles[i * 4 + 2];
                    alfa![i] = pixeles[i * 4 + 3];
                    if (alfa[i] < 255) tieneTransparenciaReal = true;
                    break;
            }
        }

        byte[] rgbComprimido = ComprimirFlate(rgb);
        byte[]? alfaComprimido = (alfa is not null && tieneTransparenciaReal) ? ComprimirFlate(alfa) : null;
        return new ImagenPdfDecodificada(ancho, alto, "/DeviceRGB", "/FlateDecode", rgbComprimido, alfaComprimido);
    }

    private static byte Paeth(byte a, byte b, byte c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return a;
        if (pb <= pc) return b;
        return c;
    }

    private static byte[] ComprimirFlate(byte[] datos)
    {
        using var salida = new MemoryStream();
        using (var zlib = new ZLibStream(salida, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(datos, 0, datos.Length);
        return salida.ToArray();
    }

    // ---------- Utilidades de formato PDF ----------

    private static string EscaparWinAnsi(string texto)
    {
        var sb = new StringBuilder(texto.Length);
        foreach (char ch in texto)
        {
            switch (ch)
            {
                case '\\': sb.Append("\\\\"); break;
                case '(': sb.Append("\\("); break;
                case ')': sb.Append("\\)"); break;
                case '\r':
                case '\n': sb.Append(' '); break;
                default:
                    // Latin-1 (0x20..0x7E y 0xA0..0xFF) coincide exactamente con WinAnsiEncoding
                    // para todo el español (tildes, ñ, ü, ¡, ¿, °) sin requerir System.Text.Encoding.CodePages.
                    sb.Append(ch <= 0xFF ? ch : ' ');
                    break;
            }
        }
        return sb.ToString();
    }

    private static List<string> DividirEnLineas(string texto, int maxCaracteres, int maxLineas)
    {
        if (texto.Length <= maxCaracteres || maxLineas <= 1)
            return [Truncar(texto, maxCaracteres)];

        var palabras = texto.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var lineas = new List<string>();
        var actual = new StringBuilder();
        foreach (string palabra in palabras)
        {
            if (actual.Length == 0)
            {
                actual.Append(palabra);
            }
            else if (actual.Length + 1 + palabra.Length <= maxCaracteres)
            {
                actual.Append(' ').Append(palabra);
            }
            else
            {
                lineas.Add(actual.ToString());
                actual.Clear();
                actual.Append(palabra);
                if (lineas.Count == maxLineas - 1)
                    break;
            }
        }

        if (lineas.Count < maxLineas)
        {
            // Anexar las palabras restantes si se cortó el bucle en la última línea.
            string construido = string.Join(' ', lineas);
            string resto = texto.Length > construido.Length ? texto.Substring(construido.Length).Trim() : actual.ToString();
            if (!string.IsNullOrEmpty(resto))
                lineas.Add(Truncar(resto, maxCaracteres));
        }

        return lineas.Count > 0 ? lineas : [Truncar(texto, maxCaracteres)];
    }

    private static string Truncar(string texto, int max) =>
        texto.Length <= max ? texto : texto.Substring(0, Math.Max(1, max - 1)) + ".";

    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}
