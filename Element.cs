using System.ComponentModel;
using System.IO;
using System.Windows.Media;

namespace CompressEverything;

/// <summary>Les teintes dont le code a besoin, les mêmes que dans la palette de la fenêtre.</summary>
internal static class Teintes
{
    public static readonly Brush Douce = Figee(0xA3, 0xA3, 0xA3);
    public static readonly Brush Signal = Figee(0xFF, 0xB0, 0x00);
    public static readonly Brush Reussite = Figee(0x5F, 0xD3, 0x8D);
    public static readonly Brush Alerte = Figee(0xFF, 0x6B, 0x5E);

    private static Brush Figee(byte rouge, byte vert, byte bleu)
    {
        var pinceau = new SolidColorBrush(Color.FromRgb(rouge, vert, bleu));
        pinceau.Freeze();
        return pinceau;
    }
}

/// <summary>Un fichier de la liste : son genre, son poids avant et après, et où il en est.</summary>
public sealed class Element : INotifyPropertyChanged
{
    private long _tailleApres;
    private string _etat = "en attente";
    private Brush _couleur = Teintes.Douce;

    public Element(string chemin)
    {
        Chemin = chemin;
        Nom = Path.GetFileName(chemin);
        Genre = Recettes.Reconnaitre(chemin);
        try
        {
            // Pour une compression sur place, ce qui compte est la place sur le disque, pas la taille du contenu.
            TailleAvant = Genre == Genre.SurPlace ? Travaux.TailleSurDisque(chemin) : new FileInfo(chemin).Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TailleAvant = 0;
        }
    }

    public string Chemin { get; set; }
    public string Nom { get; }
    public Genre Genre { get; }
    public string Type => Recettes.Libelle(Genre);
    public long TailleAvant { get; }

    /// <summary>Vrai une fois traité (compressé ou déjà au mieux), pour ne pas le refaire au lancement suivant.</summary>
    public bool Fait { get; set; }

    public long TailleApres
    {
        get => _tailleApres;
        set
        {
            _tailleApres = value;
            Prevenir(nameof(Tailles));
        }
    }

    public string Tailles => _tailleApres > 0 ? $"{Lisible(TailleAvant)}  →  {Lisible(_tailleApres)}" : Lisible(TailleAvant);

    public string Etat => _etat;
    public Brush Couleur => _couleur;

    public void Marquer(string etat, Brush couleur)
    {
        _etat = etat;
        _couleur = couleur;
        Prevenir(nameof(Etat));
        Prevenir(nameof(Couleur));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Prevenir(string propriete) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propriete));

    public static string Lisible(long octets)
    {
        const double Mo = 1024 * 1024;
        if (octets >= 1024 * Mo) return $"{octets / (1024 * Mo):0.00} Go";
        if (octets >= 10 * Mo) return $"{octets / Mo:0} Mo";
        if (octets >= Mo) return $"{octets / Mo:0.0} Mo";
        return $"{Math.Max(1, octets / 1024)} Ko";
    }

    public static string Gain(long avant, long apres)
    {
        if (avant <= 0) return "terminé";
        var ecart = (apres - avant) * 100.0 / avant;
        return ecart <= 0 ? $"−{-ecart:0} %" : $"+{ecart:0} %";
    }
}
