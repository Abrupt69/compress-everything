# Compress Everything

Le petit frère de Download Everything : **on glisse n'importe quoi, ça prend moins de place, et ça s'utilise pareil.**
Compresser ne veut pas dire « mettre dans un zip » : une vidéo reste une vidéo qui se lit, un document reste un document
qui s'édite, un programme reste un programme qui se lance.
Un seul `.exe` (Windows 10 et 11), sans installation : .NET, ffmpeg, Ghostscript et 7-Zip voyagent dedans.
© Dorian BOYER. Créé le 02/12/2026 dans l'atelier d'applis.

## S'en servir

**Télécharger l'exe** : page [Releases](https://github.com/Abrupt69/compress-everything/releases/latest), fichier
`CompressEverything.exe`. On le lance, c'est tout (rien à installer, rien à compiler).

1. Glisser des fichiers ou des dossiers (sous-dossiers compris) sur la fenêtre, ou directement sur l'icône de l'exe.
2. Choisir le **niveau** (Léger, Équilibré, Fort), la **taille** des images (Origine, Grande, Moyenne)
   et quoi faire des **originaux** :
   - **Garder** : la version allégée arrive à côté, en `nom_compresse.ext`.
   - **Remplacer** : l'original part à la corbeille (rien n'est perdu), la version allégée prend son nom.
3. **Compresser.** Un résultat qui ne pèse pas moins que l'original est jeté : le fichier est marqué « déjà au mieux ».

| Ce qu'on dépose | Ce qui ressort | Léger / Équilibré / Fort |
|---|---|---|
| Vidéo (mp4, mov, mkv, avi, webm, wmv…) | MP4 H.264 + AAC, 1080p ou 720p selon la taille | CRF 20 / 23 / 28 |
| Son sans perte (wav, aiff, flac…) | Léger : **FLAC** (aucune perte, ~2× plus léger). Sinon MP3 | — / ~165 / ~115 kbit/s |
| Son (m4a, ogg, wma…) | MP3, titres conservés | ~190 / 165 / 115 kbit/s |
| Photo (jpg, heic, tiff, bmp, avif…) | JPEG redressé (EXIF), GPS retiré, 2560 ou 1600 px | qualité 2 / 4 / 7 |
| Capture PNG, WebP | même format ; en Fort, PNG à 256 couleurs (souvent −50 à −70 %) | |
| GIF animé | WebP animé (même animation, en boucle) | 90 / 75 / 60 |
| RAW (cr2, cr3, nef, arw, dng, raf…) | JPEG, par Windows (*Raw Image Extension* du Store requise) | 94 / 85 / 72 |
| PDF | PDF (Ghostscript) | 300 / 150 / 100 dpi |
| Word, Excel, PowerPoint, LibreOffice, EPUB, BD CBZ, ZIP | même fichier, images allégées dedans, le tout resserré | comme les photos |
| SVG | SVG sans commentaires, métadonnées ni réglages d'Inkscape | |
| JSON | JSON sans espaces (mêmes données) | |
| Archive 7z, RAR, TAR, TAR.GZ… | refaite au plus serré : 7z (Windows 11 l'ouvre) ou .tar.xz | LZMA2 mx7 / mx9 / mx9 |
| **Tout le reste** (programmes, jeux, DLL, polices, textes, journaux, bases…) | **compressé sur place par Windows** (NTFS, `compact /exe`) : même fichier, même contenu à l'octet près, moins de place sur le disque | XPRESS4K / XPRESS16K / LZX |

La compression sur place ne marche que sur un disque NTFS (pas sur une clé en FAT32/exFAT). Elle n'allège pas un fichier
qu'on envoie par mail : elle libère de la place sur le disque. Un fichier compressé ainsi puis modifié redevient normal.

## Ce qui n'est volontairement pas compressé

- **Les .exe et .dll « à la UPX »** (exécutable qui se décompresse lui-même) : les antivirus les prennent pour des virus.
  Ils sont compressés sur place par Windows à la place, sans ce risque.
- **Les vieux .doc, .xls, .ppt** : format binaire fermé, impossible à réécrire sans risque. Compressés sur place.

## Pour le développeur

```powershell
dotnet test tests                       # 53 tests, de bout en bout avec les vrais ffmpeg, Ghostscript et 7-Zip du poste
..\..\outils\construire.ps1 . -Nom CompressEverything -Version 1.1.0   # l'exe dans ..\..\sorties\CompressEverything\app
pwsh -File creer-icone.ps1 [-Apercu apercu.png]                       # redessine icone.ico (deux pistons, un fichier ambre)
```

- `Recettes.cs` : genre de chaque fichier, format de sortie, lignes de commande. `Travaux.cs` : exécution, fichiers provisoires,
  « déjà au mieux », remplacement par la corbeille. Ni l'un ni l'autre ne connaît la fenêtre, d'où les tests.
- `Outils.cs` + `Charge\` : ffmpeg (pris chez Download Everything, `%LOCALAPPDATA%\Download Everything`), Ghostscript
  (`C:\Program Files\gs\gs10.08.0`) et 7-Zip (`C:\Program Files\7-Zip`) sont embarqués à la compilation, et déposés au premier
  lancement dans `%LOCALAPPDATA%\Compress Everything` seulement si le poste ne les a pas déjà.
- La fenêtre reprend tels quels les styles du « panneau avant » de Download Everything.
- ffmpeg 8 redresse seul les photos d'après l'EXIF : ne pas ajouter de rotation (le test `Photo_de_travers_est_redressee` le surveille).

## Licence

Le code de Compress Everything est sous **licence MIT** (voir `LICENSE`), libre et open source.

## Licences des outils embarqués

ffmpeg (LGPL/GPL selon la compilation, celle de Download Everything), Ghostscript 10.08 (**AGPL**, Artifex) et 7-Zip 26
(LGPL, avec la restriction unRAR : ne pas s'en servir pour recréer l'algorithme RAR, ce que l'appli ne fait pas).
Leurs textes de licence voyagent dans l'exe. Ils ne sont pas dans ce dépôt : ils sont pris sur le poste au moment de compiler. Qui diffuse l'exe compilé diffuse aussi
Ghostscript, et doit donc indiquer où trouver son code source (https://github.com/ArtifexSoftware/ghostpdl).
