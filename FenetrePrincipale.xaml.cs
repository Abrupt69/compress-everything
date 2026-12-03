using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;

namespace CompressEverything;

public partial class FenetrePrincipale : Window
{
    private readonly ObservableCollection<Element> _elements = new();
    private Travaux? _travaux;
    private bool _pret;
    private CancellationTokenSource? _arret;
    private Element? _courant;
    private string? _dernierFichier;

    public FenetrePrincipale()
    {
        InitializeComponent();
        LogoPlaque.Source = Logo.Charger("icone.ico", 24);
        Liste.ItemsSource = _elements;
        _elements.CollectionChanged += (_, _) => Rafraichir();

        var version = typeof(FenetrePrincipale).Assembly.GetName().Version;
        TexteVersion.Text = version is null ? "" : $"v{version.Major}.{version.Minor}";

        // Des fichiers lâchés sur l'icône de l'exe (ou passés par « Ouvrir avec ») arrivent directement dans la liste.
        Ajouter(Environment.GetCommandLineArgs().Skip(1));

        Loaded += async (_, _) => await PreparerLesOutils();
        Rafraichir();
    }

    /// <summary>La barre de titre prend la couleur du fond, comme dans Download Everything.</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var poignee = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        // Couleurs au format de Windows, 0x00BBVVRR. Sans effet avant Windows 11, où la barre reste sombre standard.
        var fond = 0x00141414;
        var texte = 0x00A3A3A3;
        var sombre = 1;
        _ = DwmSetWindowAttribute(poignee, 35, ref fond, sizeof(int));     // DWMWA_CAPTION_COLOR
        _ = DwmSetWindowAttribute(poignee, 36, ref texte, sizeof(int));    // DWMWA_TEXT_COLOR
        _ = DwmSetWindowAttribute(poignee, 20, ref sombre, sizeof(int));   // DWMWA_USE_IMMERSIVE_DARK_MODE
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr fenetre, int attribut, ref int valeur, int taille);

    // ---------------------------------------------------------------- outils

    private async Task PreparerLesOutils()
    {
        string? ffmpeg = Outils.TrouverFfmpeg(), gs = Outils.TrouverGhostscript(), septZip = Outils.Trouver7z();
        if (ffmpeg is null || gs is null || septZip is null)
        {
            // Premier lancement sur un poste qui n'a pas tout : ce que l'exécutable transporte est déposé dans le profil.
            TexteEtat.Text = "Préparation au premier lancement…";
            Barre.IsIndeterminate = true;
            await Task.Run(Outils.Deployer);
            Barre.IsIndeterminate = false;
            ffmpeg = Outils.TrouverFfmpeg();
            gs = Outils.TrouverGhostscript();
            septZip = Outils.Trouver7z();
        }
        _travaux = new Travaux(ffmpeg, gs, septZip, ligne => Dispatcher.InvokeAsync(() => Ecrire(ligne)));

        var manque = new List<string>();
        if (ffmpeg is null) manque.Add("ffmpeg (vidéos, sons, photos, documents Office)");
        if (gs is null) manque.Add("Ghostscript (PDF)");
        if (septZip is null) manque.Add("7-Zip (archives)");
        Bandeau.Visibility = manque.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        TexteBandeau.Text = $"Introuvable sur ce poste : {string.Join(" et ", manque)}. Ces fichiers-là seront laissés de côté.";
        TexteEtat.Text = "Prêt";
        _pret = true;
        Rafraichir();
    }

    // ----------------------------------------------------------------- liste

    private void Ajouter(IEnumerable<string> chemins)
    {
        foreach (var chemin in chemins)
        {
            if (Directory.Exists(chemin))
            {
                try
                {
                    // Tout le dossier, sous-dossiers compris, sauf ce que l'appli a déjà sorti.
                    var contenu = Directory.EnumerateFiles(chemin, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                        .Where(f => !Recettes.DejaSorti(f))
                        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    foreach (var fichier in contenu) AjouterUnFichier(fichier);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Dossier illisible, il n'apporte rien.
                }
            }
            else if (File.Exists(chemin))
            {
                AjouterUnFichier(chemin);
            }
        }
    }

    private void AjouterUnFichier(string chemin)
    {
        if (_elements.Any(v => string.Equals(v.Chemin, chemin, StringComparison.OrdinalIgnoreCase))) return;
        _elements.Add(new Element(chemin));
    }

    private void ChoisirDesFichiers(object sender, RoutedEventArgs e)
    {
        var dialogue = new Microsoft.Win32.OpenFileDialog { Title = "Choisir des fichiers à compresser", Multiselect = true, Filter = "Tous les fichiers|*.*" };
        if (dialogue.ShowDialog(this) == true) Ajouter(dialogue.FileNames);
    }

    private void ViderLaListe(object sender, RoutedEventArgs e)
    {
        _elements.Clear();
        Resultat.Visibility = Visibility.Collapsed;
        if (_pret) TexteEtat.Text = "Prêt";
    }

    private void SurvolerAvecUnDepot(object sender, DragEventArgs e)
    {
        e.Effects = _arret is null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void RecevoirUnDepot(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_arret is not null) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] chemins) Ajouter(chemins);
    }

    /// <summary>Met chaque commande dans l'état qui convient, selon qu'un travail est en cours ou non.</summary>
    private void Rafraichir()
    {
        var vide = _elements.Count == 0;
        var libre = _arret is null;

        ZoneVide.Visibility = vide ? Visibility.Visible : Visibility.Collapsed;
        ZoneListe.Visibility = vide ? Visibility.Collapsed : Visibility.Visible;
        BoutonAjouter.IsEnabled = libre;
        BoutonVider.IsEnabled = libre && !vide;

        foreach (var touche in new RadioButton[] { ChoixLeger, ChoixEquilibre, ChoixFort, ChoixOrigine, ChoixGrande, ChoixMoyenne, ChoixGarder, ChoixRemplacer })
        {
            touche.IsEnabled = libre;
            touche.Opacity = libre ? 1 : 0.5;
        }

        BoutonLancer.Content = libre ? "_Compresser" : "A_rrêter";
        BoutonLancer.IsEnabled = !libre || (_pret && _elements.Any(v => !v.Fait));
    }

    // ----------------------------------------------------------- compression

    private Reglages LireLesReglages() => new(
        ChoixLeger.IsChecked == true ? Niveau.Leger : ChoixFort.IsChecked == true ? Niveau.Fort : Niveau.Equilibre,
        ChoixOrigine.IsChecked == true ? Taille.Origine : ChoixMoyenne.IsChecked == true ? Taille.Moyenne : Taille.Grande);

    private async void LancerOuArreter(object sender, RoutedEventArgs e)
    {
        if (_arret is not null)
        {
            _arret.Cancel();
            TexteEtat.Text = "Arrêt en cours…";
            return;
        }
        if (_travaux is null) return;

        var aFaire = _elements.Where(v => !v.Fait).ToList();
        if (aFaire.Count == 0) return;

        var reglages = LireLesReglages();
        var remplacer = ChoixRemplacer.IsChecked == true;
        var arret = new CancellationTokenSource();
        _arret = arret;
        Journal.Clear();
        Resultat.Visibility = Visibility.Collapsed;
        Rafraichir();

        long avant = 0, apres = 0;
        int compresses = 0, auMieux = 0, rates = 0;
        var arrete = false;
        try
        {
            for (var rang = 0; rang < aFaire.Count; rang++)
            {
                var element = aFaire[rang];
                if (!_travaux.SaitFaire(element.Genre))
                {
                    element.Marquer("outil absent", Teintes.Alerte);
                    rates++;
                    continue;
                }
                _courant = element;
                Avancer(element, rang, aFaire.Count, 0);

                Resultat resultat;
                var r = rang;
                try
                {
                    resultat = await _travaux.Compresser(element.Chemin, element.Genre, reglages,
                        part => Dispatcher.InvokeAsync(() => { if (ReferenceEquals(_courant, element)) Avancer(element, r, aFaire.Count, part); }),
                        arret.Token);
                }
                catch (OperationCanceledException)
                {
                    element.Marquer("en attente", Teintes.Douce);
                    arrete = true;
                    break;
                }
                finally
                {
                    _courant = null;
                }

                switch (resultat.Issue)
                {
                    case Issue.Compresse:
                        var taille = resultat.TailleApres;
                        var sortie = resultat.Sortie!;
                        // Compressé sur place, le fichier est déjà le même : il n'y a rien à remplacer.
                        if (remplacer && element.Genre != Genre.SurPlace)
                        {
                            try
                            {
                                sortie = Travaux.Remplacer(element.Chemin, sortie, Recettes.ExtensionDeSortie(element.Chemin, element.Genre, reglages));
                                element.Chemin = sortie;
                            }
                            catch (Exception erreur) when (erreur is IOException or UnauthorizedAccessException or OperationCanceledException)
                            {
                                Ecrire($"L'original n'a pas pu partir à la corbeille, les deux restent : {erreur.Message}");
                            }
                        }
                        element.TailleApres = taille;
                        element.Fait = true;
                        element.Marquer(Element.Gain(element.TailleAvant, taille), Teintes.Reussite);
                        compresses++;
                        avant += element.TailleAvant;
                        apres += taille;
                        _dernierFichier = sortie;
                        break;
                    case Issue.DejaAuMieux:
                        element.Fait = true;
                        element.Marquer("déjà au mieux", Teintes.Douce);
                        auMieux++;
                        break;
                    default:
                        element.Marquer("échec", Teintes.Alerte);
                        rates++;
                        break;
                }
            }
        }
        finally
        {
            _courant = null;
            _arret = null;
            arret.Dispose();
            Barre.IsIndeterminate = false;
            Barre.Value = 0;
            BarreDesTaches.ProgressState = TaskbarItemProgressState.None;
            Rafraichir();
        }
        if (_fermerApres)
        {
            Close();
            return;
        }

        TexteEtat.Text = arrete ? "Arrêté" : rates == 0 ? "Terminé" : $"Terminé, {rates} en échec";
        if (compresses > 0 || auMieux > 0)
        {
            var phrase = compresses switch
            {
                0 => "Aucun fichier allégé",
                1 => $"1 fichier, {Element.Lisible(avant)} → {Element.Lisible(apres)} ({Element.Gain(avant, apres)})",
                _ => $"{compresses} fichiers, {Element.Lisible(avant)} → {Element.Lisible(apres)} ({Element.Gain(avant, apres)})",
            };
            if (auMieux > 0) phrase += auMieux == 1 ? " · 1 déjà au mieux" : $" · {auMieux} déjà au mieux";
            TexteResultat.Text = phrase;
            BoutonMontrer.Visibility = _dernierFichier is null ? Visibility.Collapsed : Visibility.Visible;
            Resultat.Visibility = Visibility.Visible;
        }
        // Un échec s'explique dans le journal, il s'ouvre donc de lui-même.
        if (rates > 0) Journal.Visibility = Visibility.Visible;
    }

    /// <summary>Avance la barre. <paramref name="part"/> vaut -1 quand l'outil ne dit pas où il en est (PDF, photo).</summary>
    private void Avancer(Element element, int rang, int total, double part)
    {
        var inconnu = part < 0;
        element.Marquer(inconnu || part == 0 ? "en cours" : $"{part * 100:0} %", Teintes.Signal);
        var ensemble = (rang + Math.Max(0, part)) / total;
        Barre.IsIndeterminate = inconnu && total == 1;
        Barre.Value = ensemble * 100;
        TexteEtat.Text = total > 1 ? $"{rang + 1} / {total} · {element.Nom}" : element.Nom;
        BarreDesTaches.ProgressState = TaskbarItemProgressState.Normal;
        BarreDesTaches.ProgressValue = ensemble;
    }

    private void ChangerOriginaux(object sender, RoutedEventArgs e)
    {
        if (TexteOriginaux is null) return;   // pendant la construction de la fenêtre
        TexteOriginaux.Text = ChoixRemplacer.IsChecked == true
            ? "L'original part à la corbeille, la version légère prend sa place"
            : "L'original reste où il est";
    }

    // --------------------------------------------------------- pied et sortie

    private void Ecrire(string ligne)
    {
        Journal.AppendText(ligne + Environment.NewLine);
        Journal.ScrollToEnd();
    }

    private void BasculerLeJournal(object sender, RoutedEventArgs e) =>
        Journal.Visibility = Journal.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    private void MontrerLeResultat(object sender, RoutedEventArgs e)
    {
        if (_dernierFichier is not { } fichier || !File.Exists(fichier)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{fichier}\"") { UseShellExecute = false })?.Dispose();
        }
        catch (Win32Exception)
        {
            // L'explorateur n'a pas voulu s'ouvrir, le fichier reste là où il est.
        }
    }

    /// <summary>
    /// Fenêtre fermée en plein travail : la fermeture attend que l'outil en cours soit arrêté et le fichier à moitié fait
    /// retiré (une demi-seconde en général), puis la fenêtre se ferme d'elle-même.
    /// </summary>
    private void FermerProprement(object? sender, CancelEventArgs e)
    {
        if (_arret is null) return;
        e.Cancel = true;
        _fermerApres = true;
        TexteEtat.Text = "Arrêt avant fermeture…";
        _arret.Cancel();
    }

    private bool _fermerApres;
}
