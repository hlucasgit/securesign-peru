using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Org.BouncyCastle.Asn1.Cms;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Cms;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SecureSign.Pades;

namespace SecureSign.UnitTests.Pades;

/// <summary>
/// Verifica el sello visual embebido directamente dentro del widget /Sig PAdES
/// (con imagen PNG/JPEG opcional a la izquierda y datos del firmante a la derecha,
/// en posición configurable, tanto en primera firma como en cofirma incremental)
/// y la compresión FlateDecode del diccionario /DSS (PAdES-LT).
/// </summary>
public sealed class AparienciaFirmaVisualTests
{
    private static byte[] CrearPngRgbaMinimo(int ancho, int alto)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        // IHDR: RGBA 8-bit
        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(0, 4), (uint)ancho);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4, 4), (uint)alto);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        EscribirChunkPng(ms, "IHDR", ihdr);

        // Scanlines RGBA con píxeles semi-transparentes (verifica /SMask)
        byte[] raw = new byte[alto * (1 + ancho * 4)];
        for (int y = 0; y < alto; y++)
        {
            int row = y * (1 + ancho * 4);
            raw[row] = 0; // filter None
            for (int x = 0; x < ancho; x++)
            {
                int p = row + 1 + x * 4;
                raw[p] = 200;     // R
                raw[p + 1] = 20;  // G
                raw[p + 2] = 40;  // B
                raw[p + 3] = (byte)(x == 0 ? 0 : 255); // borde transparente
            }
        }
        using var idatMs = new MemoryStream();
        using (var zlib = new ZLibStream(idatMs, CompressionLevel.Fastest, leaveOpen: true))
            zlib.Write(raw, 0, raw.Length);
        EscribirChunkPng(ms, "IDAT", idatMs.ToArray());
        EscribirChunkPng(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void EscribirChunkPng(Stream s, string tipo, byte[] datos)
    {
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(lenBuf, (uint)datos.Length);
        s.Write(lenBuf);
        byte[] tipoBytes = Encoding.ASCII.GetBytes(tipo);
        s.Write(tipoBytes);
        s.Write(datos);
        // CRC32 no es validado por nuestro decodificador mínimo, pero escribimos 4 bytes válidos de relleno.
        s.Write([0, 0, 0, 0]);
    }

    private static byte[] CrearPdfDosPaginas()
    {
        using var doc = new PdfDocument();
        doc.AddPage();
        doc.AddPage();
        using var ms = new MemoryStream();
        doc.Save(ms);
        return ms.ToArray();
    }

    private static byte[] FirmarConApariencia(byte[] pdf, CertificadoDePruebaHelper.ParFirmante firmante, AparienciaFirmaVisual apariencia)
    {
        var preparado = PdfSignaturePlaceholder.Preparar(
            pdf,
            "HENRY ALBERTO LUCAS FERNANDEZ",
            apariencia.Razon ?? "Soy el autor del documento",
            DateTimeOffset.UtcNow,
            apariencia);
        byte[] cms = CmsBuilder.Firmar(
            preparado.ContenidoCubierto,
            firmante.Certificado,
            cadenaCertificacion: null,
            datos => firmante.Rsa.SignData(datos, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        return PdfSignaturePlaceholder.Inyectar(preparado, cms);
    }

    [Fact]
    public void Primera_firma_con_imagen_png_izquierda_y_datos_derecha_es_pades_valido_y_reabrible()
    {
        using var firmante = CertificadoDePruebaHelper.GenerarFirmante("CN=Prueba Visual");
        byte[] pdfOriginal = PdfDePruebaHelper.CrearPdfMinimo("Documento con sello visual PAdES");
        byte[] png = CrearPngRgbaMinimo(16, 16);

        var apariencia = new AparienciaFirmaVisual(
            NumeroPagina: 1,
            X: 0.62, Y: 0.04, Ancho: 0.34, Alto: 0.09,
            Razon: "Soy el autor del documento",
            NumeroDocumento: "41342572",
            CodigoVerificacion: "TEST1234",
            ImagenIzquierdaBytes: png);

        byte[] firmado = FirmarConApariencia(pdfOriginal, firmante, apariencia);

        var verificacion = PdfSignatureVerifier.VerificarUltima(firmado);
        Assert.True(verificacion.Valido, verificacion.Error);

        string texto = Encoding.Latin1.GetString(firmado);
        Assert.Contains("/AP", texto);
        Assert.Contains("/Im1", texto);
        Assert.Contains("/SMask", texto);
        Assert.Contains("HENRY ALBERTO LUCAS FERNANDEZ", texto);
        Assert.Contains("41342572", texto);

        using var reabierto = PdfReader.Open(new MemoryStream(firmado), PdfDocumentOpenMode.Import);
        Assert.Equal(1, reabierto.PageCount);
    }

    [Fact]
    public void Cofirma_incremental_en_pagina_2_con_imagen_preserva_primera_firma_valida()
    {
        using var firmante1 = CertificadoDePruebaHelper.GenerarFirmante("CN=Firmante Uno");
        using var firmante2 = CertificadoDePruebaHelper.GenerarFirmante("CN=Firmante Dos");
        byte[] pdf = CrearPdfDosPaginas();
        byte[] png = CrearPngRgbaMinimo(12, 12);

        var ap1 = new AparienciaFirmaVisual(1, 0.60, 0.05, 0.32, 0.08, "Soy el autor del documento", NumeroDocumento: "11111111", ImagenIzquierdaBytes: png);
        byte[] firma1 = FirmarConApariencia(pdf, firmante1, ap1);

        var ap2 = new AparienciaFirmaVisual(2, 0.10, 0.75, 0.35, 0.09, "Doy visto bueno", NumeroDocumento: "22222222", ImagenIzquierdaBytes: png);
        byte[] firma2 = FirmarConApariencia(firma1, firmante2, ap2);

        var todas = PdfSignatureVerifier.VerificarTodas(firma2);
        Assert.Equal(2, todas.Count);
        Assert.All(todas, r => Assert.True(r.Valido, r.Error));
    }

    [Fact]
    public void PdfDssWriter_comprime_con_FlateDecode_y_PdfDssReader_recupera_bytes_exactos()
    {
        using var firmante = CertificadoDePruebaHelper.GenerarFirmante("CN=Prueba DSS Flate");
        byte[] pdf = PdfDePruebaHelper.CrearPdfMinimo("Prueba DSS comprimido");
        byte[] firmado = PdfDePruebaHelper.FirmarConCertificadoDePrueba(pdf, firmante);
        byte[] cms = PdfDePruebaHelper.CmsDeLaUltimaFirma(firmado);

        // Simula una CRL grande altamente compresible y una respuesta OCSP pequeña.
        byte[] crlSimulada = Enumerable.Repeat((byte)0x30, 50_000).ToArray();
        byte[] ocspSimulado = [0x30, 0x82, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06];

        var material = new MaterialDss([firmante.Certificado.RawData], crlSimulada, ocspSimulado);
        byte[] conDss = PdfDssWriter.AgregarDss(firmado, cms, material);

        // El PDF con DSS comprimido debe pesar mucho menos que firmado + 50 KB crudos.
        Assert.True(conDss.Length < firmado.Length + 10_000, $"Tamaño inesperado: {conDss.Length} vs base {firmado.Length}");
        Assert.Contains("/FlateDecode", Encoding.Latin1.GetString(conDss));

        var leido = PdfDssReader.Leer(conDss);
        Assert.NotNull(leido);
        Assert.Single(leido!.CrlsDer);
        Assert.Equal(crlSimulada, leido.CrlsDer[0]);
        Assert.Single(leido.OcspsDer);
        Assert.Equal(ocspSimulado, leido.OcspsDer[0]);
        Assert.True(PdfSignatureVerifier.VerificarUltima(conDss).Valido);
    }

    [Fact]
    public void Firma_pades_cumple_iso32000_byteRange_eof_y_cades_signingCertificateV2()
    {
        using var firmante = CertificadoDePruebaHelper.GenerarFirmante("CN=Prueba Estandar ETSI");
        byte[] pdfOriginal = PdfDePruebaHelper.CrearPdfMinimo("Cumplimiento ISO 32000-1 y ETSI EN 319 142-1");
        var ap = new AparienciaFirmaVisual(1, 0.60, 0.05, 0.30, 0.08, "Soy el autor del documento", NumeroDocumento: "41342572");

        byte[] firmado = FirmarConApariencia(pdfOriginal, firmante, ap);
        byte[] cms = PdfDePruebaHelper.CmsDeLaUltimaFirma(firmado);
        byte[] conDss = PdfDssWriter.AgregarDss(firmado, cms, new MaterialDss([firmante.Certificado.RawData], null, [0x30, 0x03, 0x01, 0x01, 0x00]));

        string texto = Encoding.Latin1.GetString(conDss);

        // 1) Nunca debe quedar un objeto pegado tras %%EOF (%%EOF15 0 obj rompe parsers estrictos como Firma Perú / PDFBox).
        Assert.DoesNotMatch(@"%%EOF\d", texto);

        // 2) ISO 32000-1 §12.8.1: /ByteRange debe excluir '<' y '>' de /Contents.
        var m = Regex.Match(texto, @"/ByteRange\s*\[\s*(\d+)\s+(\d+)\s+(\d+)\s+(\d+)\s*\]");
        Assert.True(m.Success);
        int b = int.Parse(m.Groups[2].Value);
        int c = int.Parse(m.Groups[3].Value);
        Assert.Equal((byte)'<', conDss[b]);
        Assert.Equal((byte)'>', conDss[c - 1]);

        // 3) ETSI EN 319 142-1 §6.3: CAdES-BES para PAdES exige id-aa-signingCertificateV2 y omite signing-time.
        var signedData = new CmsSignedData(cms);
        var signer = signedData.GetSignerInfos().GetSigners().Cast<SignerInformation>().First();
        Assert.NotNull(signer.SignedAttributes[PkcsObjectIdentifiers.IdAASigningCertificateV2]);
        Assert.Null(signer.SignedAttributes[CmsAttributes.SigningTime]);
    }
}
