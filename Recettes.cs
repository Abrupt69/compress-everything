using System.Globalization;
using System.IO;

namespace CompressEverything;

/// <summary>
/// Ce que l'appli sait compresser, reconnu à l'extension. Chaque genre ressort dans un format qui s'utilise
/// comme l'original (une vidéo se lit, un document s'édite, une archive s'ouvre). Rien n'est « mis dans un zip ».
/// </summary>
public enum Genre
{
    Video, Audio, Photo, Gif, Raw, Pdf,
    /// <summary>Un fichier fait de fichiers (Word, Excel, PowerPoint, LibreOffice, EPUB, BD CBZ, ZIP) : ses images sont allégées.</summary>
    Document,
    Svg, Json,
    /// <summary>Une archive 7z, RAR ou TAR : refaite au plus serré.</summary>
    Archive,
    /// <summary>Tout le reste : compressé sur place par Windows (NTFS), le fichier reste le même et prend moins de place sur le disque.</summary>
    SurPlace,
}

/// <summary>Léger garde la qualité et gagne un peu, Fort gagne beaucoup et se voit (ou s'entend) un peu.</summary>
public enum Niveau { Leger, Equilibre, Fort }

/// <summary>Les dimensions des images : celles d'origine, ou ramenées à une taille « grande » ou « moyenne ».</summary>
public enum Taille { Origine, Grande, Moyenne }

public sealed record Reglages(Niveau Niveau, Taille Taille);

/// <summary>
/// Les recettes : pour chaque genre, l'extension de sortie et la ligne de commande de l'outil.
/// Rien ici ne lance quoi que ce soit, tout est testé sans interface (tests\RecettesTests.cs).
/// </summary>
public static class Recettes
{
    public const string Suffixe = "_compresse";

    private static readonly Dictionary<string, Genre> ParExtension = Construire(
        (Genre.Video, ".mp4 .mov .mkv .avi .m4v .webm .wmv .mts .m2ts .ts .3gp .mpg .mpeg .flv .vob .ogv .asf .divx .f4v"),
        (Genre.Audio, ".wav .flac .aif .aiff .mp3 .m4a .aac .ogg .oga .opus .wma .alac .ape .wv .amr .ac3 .dts .mka"),
        (Genre.Photo, ".jpg .jpeg .jpe .jfif .png .bmp .tif .tiff .webp .heic .heif .avif .tga .ppm .pgm .pcx"),
        (Genre.Gif, ".gif"),
        (Genre.Raw, ".cr2 .cr3 .crw .nef .nrw .arw .srf .sr2 .dng .orf .rw2 .raf .pef .srw .x3f .3fr .iiq .rwl .erf .mrw .kdc"),
        (Genre.Pdf, ".pdf"),
        (Genre.Document, ".docx .xlsx .pptx .docm .xlsm .pptm .dotx .potx .odt .ods .odp .odg .epub .cbz .zip"),
        (Genre.Svg, ".svg"),
        (Genre.Json, ".json .geojson .webmanifest"),
        (Genre.Archive, ".7z .rar .tar .tgz .tbz .tbz2 .txz .gz .bz2 .xz"));

    private static readonly string[] SansPerte = [".wav", ".aif", ".aiff", ".flac", ".alac", ".ape", ".wv"];

    private static Dictionary<string, Genre> Construire(params (Genre genre, string extensions)[] familles)
    {
        var table = new Dictionary<string, Genre>(StringComparer.OrdinalIgnoreCase);
        foreach (var (genre, extensions) in familles)
            foreach (var e in extensions.Split(' ', StringSplitOptions.RemoveEmptyEntries)) table[e] = genre;
        return table;
    }

    public static Genre Reconnaitre(string chemin) =>
        ParExtension.TryGetValue(Path.GetExtension(chemin), out var genre) ? genre : Genre.SurPlace;

    public static string Libelle(Genre genre) => genre switch
    {
        Genre.Video => "VIDÉO",
        Genre.Audio => "AUDIO",
        Genre.Photo => "PHOTO",
        Genre.Gif => "GIF",
        Genre.Raw => "RAW",
        Genre.Pdf => "PDF",
        Genre.Document => "DOC",
        Genre.Svg => "SVG",
        Genre.Json => "JSON",
        Genre.Archive => "ARCHIVE",
        _ => "DISQUE",
    };

    /// <summary>Un fichier déjà sorti de l'appli n'est pas repris quand on dépose son dossier.</summary>
    public static bool DejaSorti(string chemin) =>
        Path.GetFileNameWithoutExtension(chemin).Contains(Suffixe, StringComparison.OrdinalIgnoreCase);

    /// <summary>Les doubles extensions d'archives, gardées entières (« sauvegarde.tar.gz » s'appelle « sauvegarde »).</summary>
    private static readonly string[] Doubles = [".tar.gz", ".tar.bz2", ".tar.xz"];

    public static string NomSansExtension(string chemin)
    {
        var nom = Path.GetFileName(chemin);
        foreach (var d in Doubles)
            if (nom.EndsWith(d, StringComparison.OrdinalIgnoreCase)) return nom[..^d.Length];
        return Path.GetFileNameWithoutExtension(nom);
    }

    public static string ExtensionDeSortie(string chemin, Genre genre, Reglages r)
    {
        var ext = Path.GetExtension(chemin).ToLowerInvariant();
        return genre switch
        {
            Genre.Video => ".mp4",
            // En Léger, un son sans perte reste sans perte (FLAC, deux fois plus léger qu'un WAV, aucune différence à l'écoute).
            Genre.Audio => r.Niveau == Niveau.Leger && SansPerte.Contains(ext) ? ".flac" : ".mp3",
            // Une capture d'écran reste en PNG (le JPEG baverait sur le texte), un WebP reste en WebP,
            // tout le reste devient du JPEG, que tout le monde sait ouvrir.
            Genre.Photo => ext is ".png" or ".webp" ? ext : ".jpg",
            Genre.Gif => ".webp",
            Genre.Raw => ".jpg",
            Genre.Archive => ext is ".7z" or ".rar" ? ".7z" : ".tar.xz",
            Genre.SurPlace => ext,
            _ => ext,
        };
    }

    /// <summary>Le fichier de sortie, à côté de l'original : « nom_compresse.ext », puis « nom_compresse (2).ext »…</summary>
    public static string Cible(string chemin, Genre genre, Reglages r)
    {
        var dossier = Path.GetDirectoryName(chemin) ?? "";
        var racine = NomSansExtension(chemin) + Suffixe;
        var ext = ExtensionDeSortie(chemin, genre, r);
        var cible = Path.Combine(dossier, racine + ext);
        for (var n = 2; File.Exists(cible); n++) cible = Path.Combine(dossier, $"{racine} ({n}){ext}");
        return cible;
    }

    // ------------------------------------------------------------------ vidéo

    public static List<string> Video(string source, string sortie, Reglages r)
    {
        var crf = r.Niveau switch { Niveau.Leger => "20", Niveau.Fort => "28", _ => "23" };
        var son = r.Niveau switch { Niveau.Leger => "192k", Niveau.Fort => "112k", _ => "160k" };
        // Le petit côté est ramené à 1080 ou 720, sans jamais agrandir ; les deux côtés restent pairs
        // comme l'encodeur l'exige, et une vidéo verticale de téléphone garde sa forme.
        var petit = r.Taille switch { Taille.Grande => 1080, Taille.Moyenne => 720, _ => 0 };
        var c = petit.ToString(CultureInfo.InvariantCulture);
        var echelle = petit == 0
            ? "scale=trunc(iw/2)*2:trunc(ih/2)*2"
            : $"scale='if(gt(iw,ih),-2,trunc(min({c},iw)/2)*2)':'if(gt(iw,ih),trunc(min({c},ih)/2)*2,-2)'";

        return
        [
            "-hide_banner", "-nostdin", "-y", "-i", source,
            "-map", "0:v:0", "-map", "0:a?",
            "-vf", echelle, "-fpsmax", "60",
            "-c:v", "libx264", "-preset", "medium", "-crf", crf, "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-b:a", son,
            "-map_metadata", "0", "-movflags", "+faststart",
            "-progress", "pipe:1", "-nostats", sortie,
        ];
    }

    // ------------------------------------------------------------------ audio

    public static List<string> Audio(string source, string sortie, Reglages r)
    {
        var args = new List<string> { "-hide_banner", "-nostdin", "-y", "-i", source, "-map", "0:a:0", "-map_metadata", "0", "-vn" };
        if (sortie.EndsWith(".flac", StringComparison.OrdinalIgnoreCase))
            args.AddRange(["-c:a", "flac", "-compression_level", "12"]);
        else
        {
            // MP3 à débit variable : environ 190, 165 et 115 kbit/s. Les titres et artistes suivent.
            var q = r.Niveau switch { Niveau.Leger => "2", Niveau.Fort => "6", _ => "4" };
            args.AddRange(["-c:a", "libmp3lame", "-q:a", q, "-id3v2_version", "3"]);
        }
        args.AddRange(["-progress", "pipe:1", "-nostats", sortie]);
        return args;
    }

    // ------------------------------------------------------------------ photo

    /// <summary>Le grand côté visé pour une photo : 2560 (écran 4K, impression A4) ou 1600 (écran, envoi).</summary>
    public static int GrandCotePhoto(Taille taille) => taille switch { Taille.Grande => 2560, Taille.Moyenne => 1600, _ => 0 };

    private static string? Reduire(int grandCote)
    {
        if (grandCote <= 0) return null;
        var g = grandCote.ToString(CultureInfo.InvariantCulture);
        return $"scale='if(gt(iw,ih),min({g},iw),-2)':'if(gt(iw,ih),-2,min({g},ih))'";
    }

    /// <summary>
    /// Une photo. ffmpeg la redresse seul d'après son orientation EXIF (une photo de téléphone tenu debout ressort debout),
    /// et les métadonnées ne suivent pas : elles portent aussi la position GPS, mieux vaut les laisser.
    /// </summary>
    public static List<string> Photo(string source, string sortie, Reglages r, int grandCote)
    {
        var ext = Path.GetExtension(sortie).ToLowerInvariant();
        var filtres = new List<string>();
        if (Reduire(grandCote) is { } echelle) filtres.Add(echelle);
        // En Fort, un PNG passe à 256 couleurs choisies pour lui (comme pngquant) : souvent deux à trois fois plus léger,
        // invisible sur une capture d'écran ou un logo. La transparence est gardée.
        if (ext == ".png" && r.Niveau == Niveau.Fort)
            filtres.Add("split[a][b];[a]palettegen=max_colors=256:reserve_transparent=1:stats_mode=single[p];[b][p]paletteuse=dither=sierra2_4a");

        var args = new List<string> { "-hide_banner", "-nostdin", "-y", "-i", source, "-map", "0:v:0", "-frames:v", "1", "-map_metadata", "-1" };
        if (filtres.Count > 0) args.AddRange(["-vf", string.Join(",", filtres)]);

        switch (ext)
        {
            case ".png":
                args.AddRange(["-c:v", "png", "-pred", "mixed", "-compression_level", "9"]);
                break;
            case ".webp":
                var qw = r.Niveau switch { Niveau.Leger => "90", Niveau.Fort => "65", _ => "80" };
                args.AddRange(["-c:v", "libwebp", "-quality", qw, "-compression_level", "6"]);
                break;
            default:
                args.AddRange(["-c:v", "mjpeg", "-q:v", QualiteJpeg(r.Niveau), "-huffman", "optimal", "-pix_fmt", "yuvj420p"]);
                break;
        }
        args.AddRange(["-update", "1", sortie]);
        return args;
    }

    private static string QualiteJpeg(Niveau n) => n switch { Niveau.Leger => "2", Niveau.Fort => "7", _ => "4" };

    /// <summary>La qualité JPEG (sur 100) quand c'est Windows qui encode (photos RAW, ou formats que ffmpeg ne lit pas).</summary>
    public static int QualiteJpegWindows(Niveau n) => n switch { Niveau.Leger => 94, Niveau.Fort => 72, _ => 85 };

    /// <summary>Un GIF animé devient un WebP animé : même animation, en boucle, souvent trois à cinq fois plus léger.</summary>
    public static List<string> Gif(string source, string sortie, Reglages r, int grandCote)
    {
        var q = r.Niveau switch { Niveau.Leger => "90", Niveau.Fort => "60", _ => "75" };
        var args = new List<string> { "-hide_banner", "-nostdin", "-y", "-i", source, "-map", "0:v:0", "-map_metadata", "-1" };
        if (Reduire(grandCote) is { } echelle) args.AddRange(["-vf", echelle]);
        args.AddRange(["-c:v", "libwebp_anim", "-quality", q, "-compression_level", "6", "-loop", "0", sortie]);
        return args;
    }

    // -------------------------------------------------------------------- PDF

    public static List<string> Pdf(string source, string sortie, Reglages r)
    {
        // /printer garde les images à 300 dpi, /ebook à 150. Fort descend à 100 dpi : lisible à l'écran, léger à envoyer.
        var args = new List<string>
        {
            "-sDEVICE=pdfwrite", "-dCompatibilityLevel=1.6", "-dNOPAUSE", "-dBATCH", "-dSAFER",
            r.Niveau == Niveau.Leger ? "-dPDFSETTINGS=/printer" : "-dPDFSETTINGS=/ebook",
            "-dDetectDuplicateImages=true", "-dCompressFonts=true",
        };
        if (r.Niveau == Niveau.Fort)
            args.AddRange(["-dColorImageResolution=100", "-dGrayImageResolution=100", "-dMonoImageResolution=300"]);
        // Ghostscript lit « % » comme un modèle de numérotation dans le nom de sortie : il faut le doubler.
        args.Add("-sOutputFile=" + sortie.Replace("%", "%%"));
        args.Add(source);
        return args;
    }

    // ------------------------------------------------------ documents (conteneurs)

    /// <summary>
    /// Le grand côté des images d'un document. Dans Word ou PowerPoint elles sont rarement affichées en grand (1920 / 1280) ;
    /// dans une BD ou un zip de photos, ce sont les pages elles-mêmes, elles gardent la taille des photos.
    /// </summary>
    public static int GrandCoteDocument(string chemin, Taille taille) =>
        Path.GetExtension(chemin).ToLowerInvariant() is ".cbz" or ".zip"
            ? GrandCotePhoto(taille)
            : taille switch { Taille.Grande => 1920, Taille.Moyenne => 1280, _ => 0 };

    /// <summary>Les images d'un document qui valent d'être recompressées (le reste est du texte ou du XML).</summary>
    public static bool ImageDeDocument(string nomEntree) =>
        Path.GetExtension(nomEntree).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png";

    /// <summary>
    /// L'entrée « mimetype » des EPUB et des documents LibreOffice doit rester la première et ne pas être compressée,
    /// sinon le fichier n'est plus reconnu.
    /// </summary>
    public static bool EntreeIntouchable(string nomEntree) => nomEntree == "mimetype";

    // ------------------------------------------------------------------ disque

    /// <summary>
    /// L'algorithme de compression transparente de Windows (compact /exe) : XPRESS 4K est le plus rapide à relire,
    /// LZX le plus serré (celui de CompactGUI pour les jeux).
    /// </summary>
    public static string AlgorithmeDisque(Niveau n) => n switch { Niveau.Leger => "XPRESS4K", Niveau.Fort => "LZX", _ => "XPRESS16K" };

    public static List<string> Compact(string fichier, Niveau n) => ["/c", "/exe:" + AlgorithmeDisque(n), "/i", "/q", fichier];
}
