using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace CompressEverything;

/// <summary>Le résultat d'un fichier : compressé, déjà au mieux (rien de gagné), ou en échec.</summary>
public enum Issue { Compresse, DejaAuMieux, Echec }

/// <summary><paramref name="Sortie"/> est le fichier obtenu (le même que la source pour une compression sur place).</summary>
public sealed record Resultat(Issue Issue, string? Sortie = null, long TailleApres = 0);

/// <summary>
/// Fait le travail, fichier par fichier, sans rien savoir de la fenêtre.
/// L'avancement est rendu entre 0 et 1, ou -1 quand il est inconnu.
/// Tout est écrit sous un nom provisoire puis renommé : jamais de fichier à moitié fait.
/// Un résultat qui ne pèse pas moins que l'original est jeté.
/// </summary>
public sealed class Travaux(string? ffmpeg, string? ghostscript, string? septZip, Action<string> journal)
{
    private static readonly Regex MotifDeDuree = new(@"Duration:\s*(\d+:\d{2}:\d{2}(?:\.\d+)?)", RegexOptions.Compiled);

    public string? Ffmpeg { get; } = ffmpeg;
    public string? Ghostscript { get; } = ghostscript;
    public string? SeptZip { get; } = septZip;

    /// <summary>Ce genre peut-il être traité avec les outils présents ?</summary>
    public bool SaitFaire(Genre genre) => genre switch
    {
        Genre.Pdf => Ghostscript is not null,
        Genre.Archive => SeptZip is not null,
        Genre.Raw or Genre.Svg or Genre.Json or Genre.SurPlace => true,
        _ => Ffmpeg is not null,
    };

    /// <summary>La place qu'un fichier occupe vraiment sur le disque (moins que sa taille s'il est compressé par Windows).</summary>
    public static long TailleSurDisque(string chemin)
    {
        var bas = GetCompressedFileSizeW(chemin, out var haut);
        if (bas == uint.MaxValue && Marshal.GetLastWin32Error() != 0) return new FileInfo(chemin).Length;
        return ((long)haut << 32) | bas;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetCompressedFileSizeW(string nom, out uint haut);

    public async Task<Resultat> Compresser(string source, Genre genre, Reglages r, Action<double> avancer, CancellationToken jeton)
    {
        journal($"=== {Path.GetFileName(source)}  [{Recettes.Libelle(genre)}]");
        if (genre == Genre.SurPlace) return await SurPlace(source, r, jeton);

        var cible = Recettes.Cible(source, genre, r);
        var ext = Recettes.ExtensionDeSortie(source, genre, r);
        var provisoire = Path.Combine(Path.GetDirectoryName(cible)!, Path.GetFileName(cible)[..^ext.Length] + ".partiel" + ext);
        try
        {
            var reussi = genre switch
            {
                Genre.Video => await LancerFfmpeg(Recettes.Video(source, provisoire, r), avancer, jeton),
                Genre.Audio => await LancerFfmpeg(Recettes.Audio(source, provisoire, r), avancer, jeton),
                Genre.Photo => await Photo(source, provisoire, r, Recettes.GrandCotePhoto(r.Taille), jeton),
                Genre.Gif => await Lancer(Ffmpeg!, Recettes.Gif(source, provisoire, r, Recettes.GrandCotePhoto(r.Taille)), null, jeton) == 0,
                Genre.Raw => await ParWindows(source, provisoire, r, Recettes.GrandCotePhoto(r.Taille), jeton),
                Genre.Pdf => await Lancer(Ghostscript!, Recettes.Pdf(source, provisoire, r), null, jeton) == 0,
                Genre.Document => await Document(source, provisoire, r, avancer, jeton),
                Genre.Svg => await Task.Run(() => Svg(source, provisoire), jeton),
                Genre.Json => await Task.Run(() => Json(source, provisoire), jeton),
                _ => await Archive(source, provisoire, r, jeton),
            };
            if (!reussi || !File.Exists(provisoire))
            {
                Supprimer(provisoire);
                return new Resultat(Issue.Echec);
            }
            var apres = new FileInfo(provisoire).Length;
            if (apres >= new FileInfo(source).Length)
            {
                journal("Le résultat n'est pas plus léger que l'original, il est jeté.");
                Supprimer(provisoire);
                return new Resultat(Issue.DejaAuMieux);
            }
            File.Move(provisoire, cible);
            return new Resultat(Issue.Compresse, cible, apres);
        }
        catch (OperationCanceledException)
        {
            Supprimer(provisoire);
            throw;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or Win32Exception
                                       or JsonException or System.Xml.XmlException or NotSupportedException or FileFormatException)
        {
            journal($"Erreur : {e.Message}");
            Supprimer(provisoire);
            return new Resultat(Issue.Echec);
        }
    }

    /// <summary>
    /// Remplace l'original par sa version allégée : l'original part à la corbeille (on peut l'y reprendre),
    /// la version allégée prend son nom (avec sa nouvelle extension si le format a changé). Rend le chemin final.
    /// </summary>
    public static string Remplacer(string source, string sortie, string extension)
    {
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(source,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        var final = Path.Combine(Path.GetDirectoryName(source)!, Recettes.NomSansExtension(source) + extension);
        if (File.Exists(final)) return sortie;   // un autre fichier porte déjà ce nom : la version allégée garde le sien
        File.Move(sortie, final);
        return final;
    }

    // ------------------------------------------------------------- par genre

    private async Task<bool> Photo(string source, string sortie, Reglages r, int grandCote, CancellationToken jeton)
    {
        if (await Lancer(Ffmpeg!, Recettes.Photo(source, sortie, r, grandCote), null, jeton) == 0) return true;
        // ffmpeg ne lit pas tous les formats (certains HEIC, TIFF exotiques) : Windows prend le relais pour le JPEG.
        if (!sortie.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)) return false;
        journal("ffmpeg ne lit pas cette photo, Windows prend le relais.");
        Supprimer(sortie);
        return await ParWindows(source, sortie, r, grandCote, jeton);
    }

    /// <summary>
    /// Une photo décodée par Windows (WIC) et réécrite en JPEG : c'est le chemin des RAW d'appareils photo.
    /// Windows les lit avec l'extension gratuite « Raw Image Extension » du Microsoft Store.
    /// </summary>
    private Task<bool> ParWindows(string source, string sortie, Reglages r, int grandCote, CancellationToken jeton)
    {
        var fini = new TaskCompletionSource<bool>();
        // Les objets image de Windows veulent un fil « STA », comme une fenêtre.
        var fil = new Thread(() =>
        {
            try
            {
                using var flux = File.OpenRead(source);
                var image = BitmapDecoder.Create(flux, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                BitmapSource resultat = image;

                var orientation = image.Metadata is BitmapMetadata m && m.GetQuery("System.Photo.Orientation") is ushort o ? o : 1;
                var angle = orientation switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
                if (angle != 0) resultat = new TransformedBitmap(resultat, new RotateTransform(angle));

                var plusGrand = Math.Max(resultat.PixelWidth, resultat.PixelHeight);
                if (grandCote > 0 && plusGrand > grandCote)
                {
                    var echelle = grandCote / (double)plusGrand;
                    resultat = new TransformedBitmap(resultat, new ScaleTransform(echelle, echelle));
                }
                resultat = new FormatConvertedBitmap(resultat, PixelFormats.Bgr24, null, 0);

                var encodeur = new JpegBitmapEncoder { QualityLevel = Recettes.QualiteJpegWindows(r.Niveau) };
                encodeur.Frames.Add(BitmapFrame.Create(resultat));
                using (var sortieFlux = File.Create(sortie)) encodeur.Save(sortieFlux);
                fini.SetResult(true);
            }
            catch (Exception e) when (e is NotSupportedException or FileFormatException or IOException or ArgumentException
                                           or InvalidOperationException or COMException or UnauthorizedAccessException or OverflowException)
            {
                journal(Path.GetExtension(source).ToLowerInvariant() is var x && Recettes.Reconnaitre(source) == Genre.Raw
                    ? $"Windows ne sait pas lire ce RAW ({x}). Installer l'extension gratuite « Raw Image Extension » du Microsoft Store, puis relancer."
                    : $"Windows ne sait pas lire cette photo : {e.Message}");
                fini.SetResult(false);
            }
        });
        fil.SetApartmentState(ApartmentState.STA);
        fil.IsBackground = true;
        fil.Start();
        return fini.Task.WaitAsync(jeton);
    }

    /// <summary>
    /// Un document fait de fichiers (Word, Excel, PowerPoint, LibreOffice, EPUB, BD CBZ, ZIP). Ses photos sont recompressées
    /// une à une, au même format et sous le même nom ; tout le reste est recopié tel quel, puis le tout resserré au maximum.
    /// Le document s'ouvre et s'édite exactement comme avant.
    /// </summary>
    private async Task<bool> Document(string source, string sortie, Reglages r, Action<double> avancer, CancellationToken jeton)
    {
        var atelier = Directory.CreateTempSubdirectory("compress-everything-");
        try
        {
            using var entree = ZipFile.OpenRead(source);
            using var flux = new FileStream(sortie, FileMode.Create, FileAccess.Write);
            using var zip = new ZipArchive(flux, ZipArchiveMode.Create);
            var images = entree.Entries.Count(e => Recettes.ImageDeDocument(e.FullName));
            var grandCote = Recettes.GrandCoteDocument(source, r.Taille);
            int faites = 0, allegees = 0;
            foreach (var e in entree.Entries)
            {
                jeton.ThrowIfCancellationRequested();
                var nouvelle = zip.CreateEntry(e.FullName,
                    Recettes.EntreeIntouchable(e.FullName) ? CompressionLevel.NoCompression : CompressionLevel.SmallestSize);
                nouvelle.LastWriteTime = e.LastWriteTime;
                byte[]? remplacement = null;
                if (Recettes.ImageDeDocument(e.FullName))
                {
                    var ext = Path.GetExtension(e.FullName).ToLowerInvariant();
                    var avant = Path.Combine(atelier.FullName, "avant" + ext);
                    var apres = Path.Combine(atelier.FullName, "apres" + (ext == ".jpeg" ? ".jpg" : ext));
                    e.ExtractToFile(avant, overwrite: true);
                    Supprimer(apres);
                    if (await Lancer(Ffmpeg!, Recettes.Photo(avant, apres, r, grandCote), null, jeton) == 0 && File.Exists(apres)
                        && new FileInfo(apres).Length < e.Length)
                    {
                        remplacement = await File.ReadAllBytesAsync(apres, jeton);
                        allegees++;
                    }
                    avancer(images == 0 ? -1 : ++faites / (double)images);
                }
                await using var ecrire = nouvelle.Open();
                if (remplacement is not null) await ecrire.WriteAsync(remplacement, jeton);
                else
                {
                    await using var lire = e.Open();
                    await lire.CopyToAsync(ecrire, jeton);
                }
            }
            journal($"{allegees} image(s) allégée(s) sur {images}.");
            return true;
        }
        finally
        {
            try { atelier.Delete(true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// Un SVG débarrassé de ce qui ne se voit pas : commentaires, métadonnées, réglages d'Inkscape, blancs entre balises.
    /// Le dessin est le même, il s'ouvre et se modifie partout.
    /// </summary>
    private static bool Svg(string source, string sortie)
    {
        XNamespace svg = "http://www.w3.org/2000/svg";
        XNamespace inkscape = "http://www.inkscape.org/namespaces/inkscape";
        XNamespace sodipodi = "http://sodipodi.sourceforge.net/DTD/sodipodi-0.dtd";
        // Les vieux SVG ont un DOCTYPE : il est ignoré (jamais téléchargé), comme le font les navigateurs.
        using var lire = System.Xml.XmlReader.Create(source, new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null });
        var doc = XDocument.Load(lire, LoadOptions.None);
        doc.DescendantNodes().OfType<XComment>().Remove();
        doc.Descendants(svg + "metadata").Remove();
        doc.Descendants(sodipodi + "namedview").Remove();
        foreach (var el in doc.Descendants())
        {
            el.Attributes().Where(a => a.Name.Namespace == inkscape || a.Name.Namespace == sodipodi
                || (a.IsNamespaceDeclaration && (a.Value == inkscape.NamespaceName || a.Value == sodipodi.NamespaceName))).Remove();
        }
        using var ecrire = System.Xml.XmlWriter.Create(sortie, new System.Xml.XmlWriterSettings
        {
            Indent = false, OmitXmlDeclaration = doc.Declaration is null, Encoding = new UTF8Encoding(false),
        });
        doc.Save(ecrire);
        return true;
    }

    /// <summary>Un JSON sans ses espaces ni ses retours à la ligne. Les données sont identiques, à l'octet près dans les valeurs.</summary>
    private static bool Json(string source, string sortie)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(source),
            new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        using var flux = File.Create(sortie);
        using var ecrire = new Utf8JsonWriter(flux, new JsonWriterOptions { Indented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        doc.WriteTo(ecrire);
        return true;
    }

    /// <summary>
    /// Une archive 7z, RAR ou TAR, ouverte puis refaite au plus serré (LZMA2, le mieux que sait 7-Zip).
    /// 7z et RAR ressortent en 7z (Windows 11 l'ouvre sans rien installer), les TAR en .tar.xz.
    /// </summary>
    private async Task<bool> Archive(string source, string sortie, Reglages r, CancellationToken jeton)
    {
        var atelier = Directory.CreateTempSubdirectory("compress-everything-");
        try
        {
            var contenu = Path.Combine(atelier.FullName, "contenu");
            // « -p » donné d'avance : une archive protégée par mot de passe échoue au lieu d'attendre qu'on le tape.
            if (await Lancer(SeptZip!, ["x", source, "-o" + contenu, "-y", "-bso0", "-bsp0", "-paucun"], null, jeton) != 0) return false;

            // Un .tar.gz se déballe en deux fois : d'abord le .gz, puis le .tar qu'il contenait.
            var seul = Directory.GetFileSystemEntries(contenu);
            if (seul.Length == 1 && seul[0].EndsWith(".tar", StringComparison.OrdinalIgnoreCase) && File.Exists(seul[0]))
            {
                var dedans = Path.Combine(atelier.FullName, "contenu-tar");
                if (await Lancer(SeptZip!, ["x", seul[0], "-o" + dedans, "-y", "-bso0", "-bsp0"], null, jeton) != 0) return false;
                contenu = dedans;
            }

            var tout = Path.Combine(contenu, "*");
            var niveau = r.Niveau == Niveau.Leger ? "-mx=7" : "-mx=9";
            if (sortie.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
                return await Lancer(SeptZip!, ["a", "-t7z", niveau, "-m0=lzma2", "-ms=on", "-mmt=on", "-bso0", "-bsp0", sortie, tout], null, jeton) == 0;

            var tar = Path.Combine(atelier.FullName, "tout.tar");
            if (await Lancer(SeptZip!, ["a", "-ttar", "-bso0", "-bsp0", tar, tout], null, jeton) != 0) return false;
            return await Lancer(SeptZip!, ["a", "-txz", niveau, "-mmt=on", "-bso0", "-bsp0", sortie, tar], null, jeton) == 0;
        }
        finally
        {
            try { atelier.Delete(true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// Tout le reste : la compression transparente de Windows (NTFS, celle de « compact /exe »).
    /// Le fichier ne change pas, ni de nom, ni de contenu, ni de place : il s'ouvre comme avant mais occupe moins de disque.
    /// Impossible sur une clé ou un disque qui n'est pas en NTFS.
    /// </summary>
    private async Task<Resultat> SurPlace(string source, Reglages r, CancellationToken jeton)
    {
        var avant = TailleSurDisque(source);
        var compact = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "compact.exe");
        try
        {
            await Lancer(compact, Recettes.Compact(source, r.Niveau), null, jeton);
        }
        catch (Win32Exception e)
        {
            journal($"Erreur : {e.Message}");
            return new Resultat(Issue.Echec);
        }
        var apres = TailleSurDisque(source);
        if (apres >= avant)
        {
            journal("Windows n'a rien pu gagner sur ce fichier (déjà compressé, trop petit, ou disque qui n'est pas en NTFS).");
            return new Resultat(Issue.DejaAuMieux);
        }
        return new Resultat(Issue.Compresse, source, apres);
    }

    // --------------------------------------------------------- les processus

    private async Task<bool> LancerFfmpeg(List<string> args, Action<double> avancer, CancellationToken jeton)
    {
        var duree = TimeSpan.Zero;
        void Lire(string ligne, bool erreur)
        {
            if (erreur)
            {
                if (duree == TimeSpan.Zero)
                {
                    var t = MotifDeDuree.Match(ligne);
                    if (t.Success && TimeSpan.TryParse(t.Groups[1].Value, CultureInfo.InvariantCulture, out var lue)) duree = lue;
                }
                journal(ligne);
                return;
            }
            // ffmpeg écrit « out_time_us=12345678 », le temps déjà encodé, en microsecondes.
            if (duree > TimeSpan.Zero && ligne.StartsWith("out_time_us=", StringComparison.Ordinal)
                && long.TryParse(ligne.AsSpan(12), NumberStyles.Integer, CultureInfo.InvariantCulture, out var micro))
                avancer(Math.Clamp(micro / 1000.0 / duree.TotalMilliseconds, 0, 1));
        }
        return await Lancer(Ffmpeg!, args, Lire, jeton) == 0;
    }

    /// <summary>Lance un outil, sans fenêtre, et rend son code de sortie. Arrêté (avec ses enfants) si on annule.</summary>
    private async Task<int> Lancer(string exe, List<string> args, Action<string, bool>? lire, CancellationToken jeton)
    {
        var demarrage = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) demarrage.ArgumentList.Add(a);
        using var p = new Process { StartInfo = demarrage };
        lire ??= (ligne, _) => journal(ligne);
        p.OutputDataReceived += (_, d) => { if (d.Data is not null) lire(d.Data, false); };
        p.ErrorDataReceived += (_, d) => { if (d.Data is not null) lire(d.Data, true); };
        p.Start();
        // Aucun outil ne doit attendre qu'on lui tape quelque chose : son entrée est fermée d'emblée.
        p.StandardInput.Close();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        try
        {
            await p.WaitForExitAsync(jeton);
        }
        catch (OperationCanceledException)
        {
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            await p.WaitForExitAsync(CancellationToken.None);
            throw;
        }
        if (p.ExitCode != 0) journal($"{Path.GetFileNameWithoutExtension(exe)} s'est arrêté avec le code {p.ExitCode}.");
        return p.ExitCode;
    }

    private static void Supprimer(string fichier)
    {
        try { File.Delete(fichier); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
