using System.IO;
using CompressEverything;
using Xunit;

public class RecettesTests
{
    private static readonly Reglages Equilibre = new(Niveau.Equilibre, Taille.Origine);

    [Theory]
    [InlineData("a.MOV", Genre.Video)]
    [InlineData("a.flac", Genre.Audio)]
    [InlineData("a.HEIC", Genre.Photo)]
    [InlineData("a.gif", Genre.Gif)]
    [InlineData("a.CR3", Genre.Raw)]
    [InlineData("a.pdf", Genre.Pdf)]
    [InlineData("a.pptx", Genre.Document)]
    [InlineData("a.epub", Genre.Document)]
    [InlineData("a.zip", Genre.Document)]
    [InlineData("a.svg", Genre.Svg)]
    [InlineData("a.json", Genre.Json)]
    [InlineData("a.rar", Genre.Archive)]
    [InlineData("a.tar.gz", Genre.Archive)]
    [InlineData("a.txt", Genre.SurPlace)]
    [InlineData("jeu.exe", Genre.SurPlace)]
    [InlineData("sans-extension", Genre.SurPlace)]
    public void Reconnait_le_genre(string nom, Genre attendu) => Assert.Equal(attendu, Recettes.Reconnaitre(nom));

    [Theory]
    [InlineData("p.png", ".png")]
    [InlineData("p.webp", ".webp")]
    [InlineData("p.heic", ".jpg")]
    [InlineData("p.TIFF", ".jpg")]
    [InlineData("a.gif", ".webp")]
    [InlineData("r.nef", ".jpg")]
    [InlineData("s.wav", ".mp3")]
    [InlineData("d.docx", ".docx")]
    [InlineData("b.cbz", ".cbz")]
    [InlineData("x.rar", ".7z")]
    [InlineData("x.tgz", ".tar.xz")]
    [InlineData("n.txt", ".txt")]
    public void Garde_un_format_utilisable(string nom, string attendue) =>
        Assert.Equal(attendue, Recettes.ExtensionDeSortie(nom, Recettes.Reconnaitre(nom), Equilibre));

    [Fact]
    public void En_leger_un_son_sans_perte_reste_sans_perte()
    {
        var leger = new Reglages(Niveau.Leger, Taille.Origine);
        Assert.Equal(".flac", Recettes.ExtensionDeSortie("s.wav", Genre.Audio, leger));
        Assert.Equal(".flac", Recettes.ExtensionDeSortie("s.flac", Genre.Audio, leger));
        Assert.Equal(".mp3", Recettes.ExtensionDeSortie("s.m4a", Genre.Audio, leger));
    }

    [Fact]
    public void Un_fichier_deja_sorti_est_reconnu()
    {
        Assert.True(Recettes.DejaSorti(@"C:\x\film_compresse.mp4"));
        Assert.True(Recettes.DejaSorti(@"C:\x\film_compresse (2).mp4"));
        Assert.False(Recettes.DejaSorti(@"C:\x\film.mp4"));
    }

    [Fact]
    public void Les_doubles_extensions_restent_entieres()
    {
        Assert.Equal("sauvegarde", Recettes.NomSansExtension(@"C:\x\sauvegarde.tar.gz"));
        Assert.Equal("photo.vacances", Recettes.NomSansExtension(@"C:\x\photo.vacances.jpg"));
        Assert.EndsWith(@"\sauvegarde_compresse.tar.xz", Recettes.Cible(@"C:\x\sauvegarde.tar.gz", Genre.Archive, Equilibre));
    }

    [Fact]
    public void La_cible_ne_remplace_jamais_un_fichier()
    {
        var dossier = Directory.CreateTempSubdirectory("ce-");
        try
        {
            var source = Path.Combine(dossier.FullName, "photo.jpeg");
            Assert.EndsWith("photo_compresse.jpg", Recettes.Cible(source, Genre.Photo, Equilibre));
            File.WriteAllText(Path.Combine(dossier.FullName, "photo_compresse.jpg"), "x");
            Assert.EndsWith("photo_compresse (2).jpg", Recettes.Cible(source, Genre.Photo, Equilibre));
        }
        finally { dossier.Delete(true); }
    }

    [Fact]
    public void Le_niveau_change_la_qualite_video()
    {
        string Crf(Niveau n) { var a = Recettes.Video("i", "o", new Reglages(n, Taille.Origine)); return a[a.IndexOf("-crf") + 1]; }
        Assert.Equal("20", Crf(Niveau.Leger));
        Assert.Equal("23", Crf(Niveau.Equilibre));
        Assert.Equal("28", Crf(Niveau.Fort));
    }

    [Fact]
    public void Un_png_passe_a_256_couleurs_seulement_en_fort()
    {
        Assert.DoesNotContain(Recettes.Photo("a.png", "b.png", Equilibre, 0), a => a.Contains("palettegen"));
        Assert.Contains(Recettes.Photo("a.png", "b.png", new Reglages(Niveau.Fort, Taille.Origine), 0), a => a.Contains("palettegen"));
    }

    [Fact]
    public void Le_pourcent_est_double_pour_ghostscript()
    {
        var a = Recettes.Pdf("in.pdf", @"C:\x\100%_compresse.pdf", Equilibre);
        Assert.Contains(@"-sOutputFile=C:\x\100%%_compresse.pdf", a);
    }

    [Fact]
    public void Images_et_entree_mimetype_des_documents()
    {
        Assert.True(Recettes.ImageDeDocument("word/media/image1.jpeg"));
        Assert.True(Recettes.ImageDeDocument("Pictures/1000.png"));
        Assert.False(Recettes.ImageDeDocument("word/media/image2.emf"));
        Assert.False(Recettes.ImageDeDocument("content.xml"));
        Assert.True(Recettes.EntreeIntouchable("mimetype"));
    }

    [Fact]
    public void La_compression_windows_suit_le_niveau()
    {
        Assert.Equal(["/c", "/exe:LZX", "/i", "/q", "jeu.exe"], Recettes.Compact("jeu.exe", Niveau.Fort));
        Assert.Equal("XPRESS4K", Recettes.AlgorithmeDisque(Niveau.Leger));
    }
}
