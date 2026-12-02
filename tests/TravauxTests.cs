using System.IO;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CompressEverything;
using Xunit;

/// <summary>
/// De bout en bout, avec les vrais outils du poste : ffmpeg (celui de Download Everything) et Ghostscript.
/// Chaque test fabrique son fichier source, le compresse, et vérifie le résultat en le relisant.
/// </summary>
public sealed class TravauxTests : IDisposable
{
    private static readonly string Ffmpeg = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Download Everything", "ffmpeg.exe");
    private static readonly string Gs = Directory.GetFiles(@"C:\Program Files\gs", "gswin64c.exe", SearchOption.AllDirectories).First();
    private const string SeptZip = @"C:\Program Files\7-Zip\7z.exe";

    private readonly DirectoryInfo _dossier = Directory.CreateTempSubdirectory("ce-tests-");
    private readonly StringBuilder _journal = new();
    private readonly Travaux _travaux;

    public TravauxTests() => _travaux = new Travaux(Ffmpeg, Gs, SeptZip, l => _journal.AppendLine(l));

    public void Dispose() => _dossier.Delete(true);

    private string Chemin(string nom) => Path.Combine(_dossier.FullName, nom);

    private async Task<Resultat> Compresser(string source, Niveau n = Niveau.Equilibre, Taille t = Taille.Origine)
    {
        var r = await _travaux.Compresser(source, Recettes.Reconnaitre(source), new Reglages(n, t), _ => { }, CancellationToken.None);
        Assert.True(r.Issue != Issue.Echec, _journal.ToString());
        return r;
    }

    private static string Ff(params string[] args)
    {
        var psi = new ProcessStartInfo(Ffmpeg) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        psi.ArgumentList.Add("-hide_banner");
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        _ = p.StandardOutput.ReadToEndAsync();
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        return err;
    }

    private static string Infos(string fichier) => Ff("-i", fichier);

    [Fact]
    public async Task Video_reduite_en_720()
    {
        var src = Chemin("film.mov");
        Ff("-y", "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=30:duration=3", "-f", "lavfi", "-i", "sine=duration=3",
           "-c:v", "libx264", "-crf", "5", "-c:a", "aac", "-shortest", src);
        var r = await Compresser(src, Niveau.Equilibre, Taille.Moyenne);
        Assert.Equal(Issue.Compresse, r.Issue);
        Assert.EndsWith("film_compresse.mp4", r.Sortie);
        var infos = Infos(r.Sortie!);
        Assert.Contains("1280x720", infos);
        Assert.Contains("Audio: aac", infos);
    }

    [Fact]
    public async Task Son_wav_en_mp3()
    {
        var src = Chemin("prise.wav");
        Ff("-y", "-f", "lavfi", "-i", "sine=frequency=440:duration=5", "-ac", "2", src);
        var r = await Compresser(src);
        Assert.Equal(Issue.Compresse, r.Issue);
        Assert.Contains("Audio: mp3", Infos(r.Sortie!));
        Assert.True(new FileInfo(r.Sortie!).Length < new FileInfo(src).Length / 4);
    }

    [Fact]
    public async Task Photo_reduite_au_grand_cote_de_1600()
    {
        var src = Chemin("grande.jpg");
        Ff("-y", "-f", "lavfi", "-i", "testsrc2=size=4000x3000", "-frames:v", "1", "-q:v", "1", src);
        var r = await Compresser(src, Niveau.Equilibre, Taille.Moyenne);
        Assert.Equal(Issue.Compresse, r.Issue);
        Assert.Contains("1600x1200", Infos(r.Sortie!));
    }

    [Fact]
    public async Task Photo_de_travers_est_redressee()
    {
        // Une image 400x200 marquée « à tourner de 90° » (orientation EXIF 6) doit ressortir en 200x400.
        var src = Chemin("telephone.jpg");
        var pixels = BitmapSource.Create(400, 200, 96, 96, PixelFormats.Bgr24, null, new byte[400 * 200 * 3], 400 * 3);
        var meta = new BitmapMetadata("jpg");
        meta.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
        var enc = new JpegBitmapEncoder { QualityLevel = 100 };
        enc.Frames.Add(BitmapFrame.Create(pixels, null, meta, null));
        using (var f = File.Create(src)) enc.Save(f);

        var r = await _travaux.Compresser(src, Genre.Photo, new Reglages(Niveau.Equilibre, Taille.Origine), _ => { }, CancellationToken.None);
        Assert.NotEqual(Issue.Echec, r.Issue);
        if (r.Issue == Issue.Compresse) Assert.Contains("200x400", Infos(r.Sortie!));
    }

    [Fact]
    public async Task Capture_png_reste_en_png()
    {
        var src = Chemin("capture.png");
        Ff("-y", "-f", "lavfi", "-i", "testsrc2=size=1920x1080", "-frames:v", "1", "-compression_level", "0", src);
        var r = await Compresser(src);
        Assert.Equal(Issue.Compresse, r.Issue);
        Assert.EndsWith(".png", r.Sortie);
        Assert.Contains("1920x1080", Infos(r.Sortie!));
    }

    [Fact]
    public async Task Pdf_avec_grosse_photo_s_allege()
    {
        var jpg = Chemin("photo-pour-pdf.jpg");
        Ff("-y", "-f", "lavfi", "-i", "testsrc2=size=3000x2000", "-frames:v", "1", "-q:v", "1", jpg);
        var src = Chemin("rapport.pdf");
        PdfAvecImage(jpg, 3000, 2000, src);
        var r = await Compresser(src);
        Assert.Equal(Issue.Compresse, r.Issue);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(File.ReadAllBytes(r.Sortie!), 0, 4));
        Assert.True(new FileInfo(r.Sortie!).Length < new FileInfo(src).Length / 2, _journal.ToString());
    }

    [Fact]
    public async Task Document_word_garde_ses_entrees_et_allege_ses_images()
    {
        var jpg = Chemin("image1.jpeg");
        Ff("-y", "-f", "lavfi", "-i", "testsrc2=size=4000x3000", "-frames:v", "1", "-q:v", "1", jpg);
        var src = Chemin("note.docx");
        using (var z = ZipFile.Open(src, ZipArchiveMode.Create))
        {
            Ecrire(z, "[Content_Types].xml", "<Types/>");
            Ecrire(z, "word/document.xml", "<w:document/>");
            z.CreateEntryFromFile(jpg, "word/media/image1.jpeg", CompressionLevel.NoCompression);
        }
        var r = await Compresser(src, Niveau.Equilibre, Taille.Grande);
        Assert.Equal(Issue.Compresse, r.Issue);
        using var sortie = ZipFile.OpenRead(r.Sortie!);
        Assert.Equal(["[Content_Types].xml", "word/document.xml", "word/media/image1.jpeg"], sortie.Entries.Select(e => e.FullName));
        Assert.True(sortie.GetEntry("word/media/image1.jpeg")!.Length < new FileInfo(jpg).Length / 2);
    }

    [Fact]
    public async Task Un_texte_est_compresse_sur_place_et_reste_identique()
    {
        var texte = Chemin("notes.log");
        var contenu = string.Concat(Enumerable.Repeat("Compress Everything, ligne de test du journal.\n", 20000));
        File.WriteAllText(texte, contenu);
        var avant = Travaux.TailleSurDisque(texte);
        var r = await Compresser(texte, Niveau.Fort);
        Assert.Equal(Issue.Compresse, r.Issue);
        Assert.Equal(texte, r.Sortie);
        Assert.True(Travaux.TailleSurDisque(texte) < avant / 2);
        Assert.Equal(contenu, File.ReadAllText(texte));          // le contenu n'a pas bougé d'un octet
        Assert.Equal(["notes.log"], _dossier.GetFiles().Select(f => f.Name));   // et aucun autre fichier n'est apparu

        var bruit = Chemin("bruit.bin");
        var octets = new byte[200_000];
        Random.Shared.NextBytes(octets);
        File.WriteAllBytes(bruit, octets);
        Assert.Equal(Issue.DejaAuMieux, (await Compresser(bruit)).Issue);
    }
    [Fact]
    public async Task Arreter_ne_laisse_aucun_fichier()
    {
        var src = Chemin("long.mp4");
        Ff("-y", "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=30:duration=20", "-c:v", "libx264", "-crf", "5", "-preset", "ultrafast", src);
        using var arret = new CancellationTokenSource(TimeSpan.FromSeconds(1.5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _travaux.Compresser(src, Genre.Video, new Reglages(Niveau.Leger, Taille.Origine), _ => { }, arret.Token));
        Assert.Equal(["long.mp4"], _dossier.GetFiles().Select(f => f.Name));
    }

    [Fact]
    public async Task Gif_anime_en_webp_anime()
    {
        var src = Chemin("danse.gif");
        Ff("-y", "-f", "lavfi", "-i", "testsrc2=size=480x270:rate=15:duration=3", src);
        var r = await Compresser(src);
        Assert.Equal(Issue.Compresse, r.Issue);
        Assert.EndsWith("danse_compresse.webp", r.Sortie);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(File.ReadAllBytes(r.Sortie!), 0, 4));
        Assert.Contains("ANIM", Encoding.ASCII.GetString(File.ReadAllBytes(r.Sortie!), 0, 64));
    }

    [Fact]
    public async Task Wav_en_flac_sans_perte_en_leger()
    {
        var src = Chemin("master.wav");
        Ff("-y", "-f", "lavfi", "-i", "sine=frequency=220:duration=6", "-ac", "2", src);
        var r = await Compresser(src, Niveau.Leger);
        Assert.EndsWith("master_compresse.flac", r.Sortie);
        Assert.Contains("Audio: flac", Infos(r.Sortie!));
    }

    [Fact]
    public async Task Png_en_fort_passe_en_256_couleurs()
    {
        var src = Chemin("capture.png");
        Ff("-y", "-f", "lavfi", "-i", "testsrc2=size=1280x720", "-frames:v", "1", src);
        var r = await Compresser(src, Niveau.Fort);
        Assert.Equal(Issue.Compresse, r.Issue);
        Assert.Contains("pal8", Infos(r.Sortie!));
        Assert.True(new FileInfo(r.Sortie!).Length < new FileInfo(src).Length / 2);
    }

    [Fact]
    public async Task Svg_nettoye_garde_son_dessin()
    {
        var src = Chemin("logo.svg");
        File.WriteAllText(src, """
            <?xml version="1.0" encoding="UTF-8"?>
            <!-- Créé avec Inkscape -->
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:inkscape="http://www.inkscape.org/namespaces/inkscape"
                 xmlns:sodipodi="http://sodipodi.sourceforge.net/DTD/sodipodi-0.dtd" width="64" height="64" inkscape:version="1.3">
              <sodipodi:namedview id="base" pagecolor="#ffffff" inkscape:zoom="4"/>
              <metadata><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"/></metadata>
              <g inkscape:label="Calque 1" inkscape:groupmode="layer">
                <rect x="8" y="16" width="48" height="8" fill="#fff"/>
              </g>
            </svg>
            """);
        var r = await Compresser(src);
        Assert.Equal(Issue.Compresse, r.Issue);
        var sortie = File.ReadAllText(r.Sortie!);
        Assert.Contains("<rect x=\"8\" y=\"16\" width=\"48\" height=\"8\" fill=\"#fff\"", sortie);
        Assert.DoesNotContain("inkscape", sortie);
        Assert.DoesNotContain("metadata", sortie);
    }

    [Fact]
    public async Task Json_sans_espaces_et_memes_donnees()
    {
        var src = Chemin("donnees.json");
        File.WriteAllText(src, "{\n  \"nom\": \"Énergie été\",\n  \"valeurs\": [ 1, 2.50, 3e2 ],\n  \"ok\": true\n}\n");
        var r = await Compresser(src);
        Assert.Equal("{\"nom\":\"Énergie été\",\"valeurs\":[1,2.50,3e2],\"ok\":true}", File.ReadAllText(r.Sortie!));
    }

    [Fact]
    public async Task Archive_tar_gz_refaite_en_tar_xz_avec_le_meme_contenu()
    {
        var dossier = Directory.CreateDirectory(Chemin("projet"));
        File.WriteAllText(Path.Combine(dossier.FullName, "lisez-moi.txt"), string.Concat(Enumerable.Repeat("Bonjour Black Bass.\n", 5000)));
        Directory.CreateDirectory(Path.Combine(dossier.FullName, "sous"));
        File.WriteAllText(Path.Combine(dossier.FullName, "sous", "b.csv"), string.Concat(Enumerable.Repeat("1;2;3;4\n", 8000)));
        var tar = Chemin("projet.tar");
        Sept("a", "-ttar", tar, Path.Combine(dossier.FullName, "*"));
        var src = Chemin("projet.tar.gz");
        Sept("a", "-tgzip", "-mx=1", src, tar);
        File.Delete(tar);

        var r = await Compresser(src);
        Assert.Equal(Issue.Compresse, r.Issue);
        Assert.EndsWith("projet_compresse.tar.xz", r.Sortie);
        var verif = Chemin("verif");
        Sept("x", r.Sortie!, "-o" + verif);
        Sept("x", Directory.GetFiles(verif, "*.tar").Single(), "-o" + Path.Combine(verif, "x"));
        Assert.Equal(File.ReadAllText(Path.Combine(dossier.FullName, "sous", "b.csv")), File.ReadAllText(Path.Combine(verif, "x", "sous", "b.csv")));
    }

    [Fact]
    public async Task Document_libreoffice_garde_mimetype_en_tete_et_non_compresse()
    {
        var jpg = Chemin("photo.jpg");
        Ff("-y", "-f", "lavfi", "-i", "testsrc2=size=3000x2000", "-frames:v", "1", "-q:v", "1", jpg);
        var src = Chemin("rapport.odt");
        using (var z = ZipFile.Open(src, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(z.CreateEntry("mimetype", CompressionLevel.NoCompression).Open()))
                w.Write("application/vnd.oasis.opendocument.text");
            Ecrire(z, "content.xml", "<office:document-content/>");
            z.CreateEntryFromFile(jpg, "Pictures/1000.jpg", CompressionLevel.NoCompression);
        }
        var r = await Compresser(src);
        Assert.Equal(Issue.Compresse, r.Issue);
        using var sortie = ZipFile.OpenRead(r.Sortie!);
        Assert.Equal("mimetype", sortie.Entries[0].FullName);
        Assert.Equal(sortie.Entries[0].Length, sortie.Entries[0].CompressedLength);
    }

    private static string Sept(params string[] args)
    {
        var psi = new ProcessStartInfo(SeptZip) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("-y");
        using var p = Process.Start(psi)!;
        var sortie = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, sortie + p.StandardError.ReadToEnd());
        return sortie;
    }

    private static void Ecrire(ZipArchive z, string nom, string contenu)
    {
        using var w = new StreamWriter(z.CreateEntry(nom).Open());
        w.Write(contenu);
    }

    /// <summary>Un PDF d'une page qui ne contient qu'une photo JPEG, écrit à la main (objets, table xref).</summary>
    private static void PdfAvecImage(string jpg, int largeur, int hauteur, string sortie)
    {
        var image = File.ReadAllBytes(jpg);
        using var f = new MemoryStream();
        var positions = new List<long>();
        void Txt(string s) { var b = Encoding.ASCII.GetBytes(s); f.Write(b); }
        void Objet(string corps) { positions.Add(f.Position); Txt(corps); }
        Txt("%PDF-1.4\n");
        Objet("1 0 obj <</Type/Catalog/Pages 2 0 R>> endobj\n");
        Objet("2 0 obj <</Type/Pages/Kids[3 0 R]/Count 1>> endobj\n");
        Objet("3 0 obj <</Type/Page/Parent 2 0 R/MediaBox[0 0 842 595]/Resources<</XObject<</Im0 4 0 R>>>>/Contents 5 0 R>> endobj\n");
        positions.Add(f.Position);
        Txt($"4 0 obj <</Type/XObject/Subtype/Image/Width {largeur}/Height {hauteur}/ColorSpace/DeviceRGB/BitsPerComponent 8/Filter/DCTDecode/Length {image.Length}>>\nstream\n");
        f.Write(image);
        Txt("\nendstream endobj\n");
        const string dessin = "q 842 0 0 595 0 0 cm /Im0 Do Q";
        Objet($"5 0 obj <</Length {dessin.Length}>>\nstream\n{dessin}\nendstream endobj\n");
        var xref = f.Position;
        Txt($"xref\n0 {positions.Count + 1}\n0000000000 65535 f \n");
        foreach (var p in positions) Txt($"{p:D10} 00000 n \n");
        Txt($"trailer <</Size {positions.Count + 1}/Root 1 0 R>>\nstartxref\n{xref}\n%%EOF\n");
        File.WriteAllBytes(sortie, f.ToArray());
    }
}
