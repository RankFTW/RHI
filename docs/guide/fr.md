# RHI — Guide détaillé

Ce guide couvre toutes les fonctionnalités de RHI (ReShade HDR Installer) à partir de la version 2.9.7.7. Pour un aperçu rapide, consultez le [README](../../README.md). Pour de l’aide, rejoignez le [Discord](https://discord.gg/ultraplace).

Aussi disponible en [Anglais](/docs/DETAILED_GUIDE.md)

> **Uniquement en solo.** ReShade avec support des extensions, OptiScaler, les mods de génération d’images et les modifications DLSS/Streamline peuvent déclencher l’anti-cheat dans les jeux en ligne. Désinstallez-les avant de jouer en multijoueur.

**Nouveau sur RHI ?** Lisez la [Partie 1](#partie-1--premiers-pas), puis revenez au reste quand vous en aurez besoin. Chaque partie est indépendante.

---

## Sommaire

**[Partie 1 : Premiers pas](#partie-1--premiers-pas)**
- [Configuration requise](#configuration-requise) · [Installation de RHI](#installation-de-rhi) · [Premier lancement](#premier-lancement) · [Ajouter un jeton GitHub](#ajouter-un-jeton-github-recommandé) · [Votre premier jeu, étape par étape](#votre-premier-jeu-étape-par-étape)

**[Partie 2 : Se repérer dans l’interface](#partie-2--se-repérer-dans-linterface)**
- [Présentations](#présentations) · [Barre supérieure](#barre-supérieure) · [Liste des jeux et recherche](#liste-des-jeux-et-recherche) · [La page d’un jeu](#la-page-dun-jeu) · [Paramètres du jeu ⚙](#paramètres-du-jeu-) · [Spotlight](#présentation-spotlight) · [Modifier la mise en page](#modifier-la-mise-en-page) · [Collections](#collections-de-jeux) · [Manette](#prise-en-charge-des-manettes) · [Couleurs et tailles](#couleurs-et-tailles) · [Langue](#langue) · [Barre d’état](#barre-détat) · [Retour, Avant et clavier](#retour-avant-et-clavier)

**[Partie 3 : Votre bibliothèque de jeux](#partie-3--votre-bibliothèque-de-jeux)**
- [Boutiques prises en charge](#boutiques-prises-en-charge) · [Détection du moteur et de l’API graphique](#détection-du-moteur) · [Ajouter des jeux](#ajouter-un-jeu-manuellement) · [Dossiers de jeux personnalisés](#dossiers-de-jeux-personnalisés) · [Retirer un jeu de RHI](#retirer-un-jeu-de-rhi) · [Désinstaller un jeu](#désinstaller-un-jeu) · [Renommer et masquer](#renommer-masquer-et-favoris) · [Déplacement d’un jeu](#quand-un-jeu-est-déplacé) · [Actualiser complètement un jeu](#actualiser-complètement-un-jeu)

**[Partie 4 : ReShade et mods HDR](#partie-4--reshade-et-mods-hdr)**
- [Préréglages Optimiser](#préréglages-optimiser) · [Composants](#composants) · [Anti-cheat et VAC](#anti-cheat-et-avertissements-vac) · [ReShade](#reshade) · [RenoDX](#renodx) · [RTX HDR et Auto HDR](#rtx-hdr-et-auto-hdr) · [Luma Framework](#luma-framework) · [RE Framework](#re-framework) · [DOF Fix](#dof-fix) · [Limiteurs de frames](#limiteurs-de-frames)

**[Partie 5 : Shaders, extensions et préréglages](#partie-5--shaders-extensions-et-préréglages)**
- [Packs de shaders](#packs-de-shaders) · [Extensions ReShade](#extensions-reshade) · [Préréglages ReShade](#préréglages-reshade) · [Vos propres fichiers ReShade.ini](#vos-propres-fichiers-reshadeini)

**[Partie 6 : DLSS et paramètres NVIDIA](#partie-6--dlss-et-paramètres-nvidia)**
- [DLSS / Streamline](#dlss--streamline) · [Rendu Neural (DLSS 5)](#rendu-neural-dlss-5) · [Paramètres du pilote](#paramètres-du-pilote) · [Mises à jour du pilote NVIDIA](#mises-à-jour-du-pilote-nvidia) · [Génération multi-images](#génération-multi-images-rtx-série-50)

**[Partie 7 : Extras](#partie-7--extras)**
- [Contenu des Extras](#contenu-des-extras) · [OptiScaler](#optiscaler) · [Unity Upscaler Bridge](#unity-upscaler-bridge) · [Outils de génération d’images](#outils-de-génération-dimages) · [BFI Presenter](#bfi-presenter) · [HDR Bridge](#hdr-bridge) · [DXVK et dgVoodoo2](#dxvk-et-dgvoodoo2) · [DLL personnalisées](#dll-personnalisées) · [Anti-Deadzone](#anti-deadzone) · [Gyro4All](#gyro4all-visée-gyroscopique-à-la-manette)

**[Partie 8 : Expérimental](#partie-8--expérimental)**
- [URTI](#urti-réflexions-tracées-par-rayons) · [FrameWarp](#framewarp-reprojection) · [Reflex2Warp](#reflex2warp-nvidia-reflex-2-frame-warp) · [CRCGI](#crcgi-illumination-globale)

**[Partie 9 : Jouer à vos jeux](#partie-9--jouer-à-vos-jeux)**
- [Lancement](#lancer-les-jeux) · [Mode sans échec](#mode-sans-échec-sans-mods) · [Commutation HDR et résolution](#commutation-automatique-hdr) · [Disposition d’affichage au lancement](#disposition-daffichage-au-lancement) · [Modes d’affichage](#modes-daffichage-moniteur--tv) · [Superposition de RHI](#superposition-de-rhi) · [Suspension et reprise (Permutation Rapide)](#suspension-et-reprise-permutation-rapide) · [Enregistrement du gameplay, Rediffusion Instantanée, RHI Pictures et captures HDR](#enregistrement-du-gameplay-rediffusion-instantanée-rhi-pictures-et-captures-hdr) · [Captures d’écran](#captures-décran) · [Succès](#succès) · [Barre système et jump list](#barre-système-et-jump-list)

**[Partie 10 : La page Paramètres](#partie-10--la-page-paramètres)**

**[Partie 11 : Mises à jour, sauvegardes et maintenance](#partie-11--mises-à-jour-sauvegardes-et-maintenance)**
- [Tout mettre à jour](#tout-mettre-à-jour) · [Vérifications automatiques](#vérifications-automatiques-et-en-arrière-plan) · [Mises à jour de l’application et versions bêta](#mises-à-jour-de-lapplication) · [Sauvegarde et restauration](#sauvegarde-et-restauration) · [Où sont passés les Game Overrides, et Gestion](#où-sont-passés-les-game-overrides)

**[Partie 12 : Autres façons d’installer](#partie-12--autres-façons-dinstaller)**
- [Glisser-déposer](#glisser-déposer) · [Dossier de surveillance des extensions](#dossier-de-surveillance-des-extensions) · [Jeux Vulkan](#jeux-vulkan) · [Ryubing](#ryubing-émulateur-nintendo-switch) · [Liens des jeux](#liens--nexus-pcgamingwiki-uw-fix-ultra) · [ZeroHook, Starlit Observatory et Ultra+ Mod Manager](#zerohook-starlit-observatory-et-ultra-mod-manager) · [RHI.Cli et MCP](#rhicli-scripts-et-assistants-ia)

**[Partie 13 : Référence](#partie-13--référence)**
- [Données distantes](#données-distantes) · [Où RHI stocke ses fichiers](#stockage-des-données-et-journaux) · [Emplacement des données](#emplacement-des-données) · [Dépannage](#dépannage) · [Composants tiers](#composants-tiers)

---

# Partie 1 : Premiers pas

## Configuration requise

- Windows 10 (version 1809 ou ultérieure) ou Windows 11, 64 bits.
- [L’environnement d’exécution de bureau .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0). L’installateur vérifie sa présence et ouvre la page de téléchargement Microsoft s’il est manquant.
- L’environnement d’exécution Windows App 2.5. S’il est manquant ou endommagé, RHI l’indique au démarrage et propose d’ouvrir le [téléchargement](https://aka.ms/windowsappsdk/2.5/latest/windowsappruntimeinstall-x64.exe).
- Une carte graphique NVIDIA pour les préréglages DLSS, les paramètres du pilote et le Rendu Neural. ReShade, RenoDX, Luma et OptiScaler fonctionnent sur n’importe quelle carte.

## Installation de RHI

1. Téléchargez l’installateur depuis la [dernière version](https://github.com/RankFTW/RHI/releases/latest) et lancez-le.
2. Choisissez le dossier d’installation (`C:\Program Files\RHI` par défaut). L’assistant vous le demande toujours, vous pouvez donc déplacer RHI plus tard en le réinstallant.
3. Démarrez RHI depuis le menu Démarrer (ou l’icône du bureau, si vous avez coché l’option).

Les mises à jour de RHI s’installent dans le dossier depuis lequel vous lancez RHI.

La désinstallation de RHI via Windows supprime également le Mode Administrateur et efface les données de RHI (`%LOCALAPPDATA%\RHI\`, ou le dossier `Data` à côté de `RHI.exe` si vous les conservez là), y compris vos paramètres. Les mods déjà présents dans vos jeux restent en place. Si vous prévoyez de réinstaller, faites d’abord une [sauvegarde](#sauvegarde-et-restauration).

## Premier lancement

La première fois que RHI démarre, une fenêtre **Bienvenue dans RHI** (redimensionnable) pose quelques questions :

1. **Langue** : la langue d’affichage de RHI. Voir [Langue](#langue).
2. **Où RHI doit-il stocker ses données ?**
   - **Dossier AppData** : `%LOCALAPPDATA%\RHI`, comme auparavant.
   - **Dossier d’installation** : un dossier `Data` à côté de `RHI.exe`. Paramètres, journaux, caches et mods téléchargés y sont tous conservés, ce qui convient à une installation portable. Cela fonctionne aussi avec le Mode Administrateur dans Program Files.
   Vous pouvez basculer entre les deux plus tard ; voir [Emplacement des données](#emplacement-des-données).
3. **Comment RHI doit-il gérer ReShade ?**
   - **Gérez-le pour moi** (recommandé) : RHI installe et met à jour ReShade dans chaque jeu avec le bon nom de DLL, et maintient vos packs de shaders dans chaque jeu. Les shaders déjà présents dans un dossier de jeu sont d’abord sauvegardés.
   - **Je le gère moi-même** : pour une configuration ReShade personnalisée à la main. RHI n’installera, ne mettra pas à jour ni ne modifiera ReShade ou les shaders dans vos jeux.
4. **Ajouter un jeton GitHub** (recommandé, optionnel) : voir [ci-dessous](#ajouter-un-jeton-github-recommandé). Collez-le et cliquez sur **Vérifier et enregistrer**.
5. **Vous venez d’un autre PC, ou d’un reformatage ?** Cliquez sur **Choisir une sauvegarde...** pour restaurer une sauvegarde RHI, ou **Ne pas restaurer**. Voir [Sauvegarde et restauration](#sauvegarde-et-restauration).

Cliquez sur **Commencer**. RHI scanne ensuite votre bibliothèque. Les lancements suivants affichent directement votre bibliothèque et la rescannent en arrière-plan. Vous pouvez modifier tous ces choix plus tard dans les Paramètres.

## Ajouter un jeton GitHub (recommandé)

La plupart des téléchargements de RHI proviennent de GitHub. Sans jeton, GitHub autorise 60 requêtes par heure, et une fois ce quota atteint, les téléchargements et vérifications de mises à jour échouent jusqu’à la réinitialisation de l’heure. Un jeton porte la limite à 5 000.

1. Allez sur [github.com/settings/tokens](https://github.com/settings/tokens) et choisissez **Generate new token (classic)**. Une date d’expiration et un nom quelconques feront l’affaire. Laissez toutes les cases décochées ; le jeton n’a besoin d’aucune permission.
2. Copiez le jeton (il commence par `ghp_` ou `github_pat_`).
3. Dans RHI, ouvrez **Paramètres → Comptes & Données → Jeton GitHub**, collez-le dans **Jeton** et cliquez sur **Enregistrer**.

RHI vérifie le jeton, le stocke dans `%LOCALAPPDATA%\RHI\github_api.txt` et l’utilise immédiatement. **Supprimer** l’efface. Le jeton est uniquement envoyé à `api.github.com` et n’est pas inclus dans les sauvegardes. Si GitHub cesse de l’accepter (expiré ou révoqué), RHI vous prévient par une fenêtre contextuelle avec un lien pour en créer un nouveau.

## Votre premier jeu, étape par étape

Ceci configure le HDR dans un jeu. Cela prend environ une minute.

1. **Choisissez le jeu** dans la liste de gauche (ou sa couverture dans Spotlight). Tapez dans la zone de recherche pour le trouver.
2. **Installez le mod HDR.** Dans **Composants**, cliquez sur **Installer** sur la ligne **RenoDX HDR** (ou **Luma**, si le jeu dispose d’un mod Luma). RHI installe d’abord ReShade, sous le bon nom de fichier pour le jeu (et RE Framework avant sur les jeux RE Engine). Si le bouton d’installation affiche **◄**, cliquez d’abord sur **Info** : il contient des notes pour ce jeu.
3. **Optionnel : ajoutez un limiteur de frames.** Cliquez sur **Installer** sur **ReLimiter** ou **Display Commander**.
4. **Lancez le jeu** avec **▶ Lancer**. Activez le HDR dans les paramètres du jeu s’il dispose d’une option HDR. Appuyez sur **Home** dans le jeu pour ouvrir ReShade et ajuster le mod.

À savoir :

- Une étiquette violette **Mettre à jour** signifie qu’une version plus récente est disponible. **Tout mettre à jour** dans la barre supérieure met tout à jour en une fois.
- Le bouton **✕** de chaque ligne retire ce composant, et RHI remet en place tout ce qu’il avait remplacé.
- **Aide → Démarrage rapide** affiche un court tutoriel dans RHI.
- **Pressé ?** Cliquez sur **Optimiser** à côté du nom du jeu. Cela fait tout ce qui précède, plus le DLSS le plus récent et ses préréglages, en un clic. Voir [Préréglages Optimiser](#préréglages-optimiser).

---

# Partie 2 : Se repérer dans l’interface

![La fenêtre principale de RHI](../images/game_view.png)

## Présentations

RHI propose trois présentations. Basculez avec le bouton de présentation de la barre supérieure (il affiche celle en cours, par exemple **Spotlight ▾**). Tous les paramètres sont disponibles dans chaque présentation, et RHI se souvient de celle que vous avez utilisée en dernier.

| Présentation | Aspect |
|---|---|
| **Tabs** (par défaut pour les nouvelles installations) | La liste des jeux à gauche, avec la page du jeu affichée en Vue d’ensemble et un onglet par section. |
| **Classic+** | La même liste de jeux, avec la page du jeu sélectionné sous forme d’une longue page de sections repliables. |
| **Spotlight** | L’illustration du jeu en haut, vos jeux sous forme d’étagère de couvertures, et des sections qui glissent depuis le côté. Fonctionne avec une manette. Voir [Présentation Spotlight](#présentation-spotlight). |

Paramètres, À propos et Démarrage rapide s’ouvrent en pages complètes. Cliquez à nouveau sur l’engrenage **Paramètres**, ou sur le logo RHI, pour revenir à vos jeux. La fenêtre se souvient de sa taille, de sa position et de son état maximisé. Sa taille minimale est de 1220 × 800.

## Barre supérieure

| Élément | Fonction |
|---|---|
| Logo **RHI** | Retourne à vos jeux depuis Paramètres, À propos ou Démarrage rapide. |
| **Mods disponibles** | Une liste avec recherche de tous les jeux pris en charge avec les colonnes **RenoDX**, **Luma** et **Ultra+**. ✓ = complet, 🔨 = en cours, ✗ = aucun. Cliquez sur une coche pour télécharger le fichier du mod, ou ouvrir sa page s’il n’y a pas de téléchargement direct. Les compteurs **Mods RenoDX**, **Mods Luma** et **Mods Ultra+** en haut ouvrent la page web de chaque liste. Tapez `RenoDX`, `Luma` ou `Ultra+` au début de la recherche pour n’afficher que ce type (par exemple `luma dead`). Un badge vert **Nouveau** apparaît lorsque de nouveaux mods sont arrivés depuis votre dernière consultation. |
| **Shaders & Extensions** | **Shaders globaux** (le sélecteur de packs de shaders) et **Extensions globales** (le sélecteur d’extensions). |
| **ZeroHook** | Ouvre [ZeroHook](#zerohook-starlit-observatory-et-ultra-mod-manager), en le téléchargeant d’abord si nécessaire. Masquez-le dans Paramètres → Outils & Maintenance → **ZeroHook**. |
| **Starlit Observatory** | Ouvre [Starlit Observatory](#zerohook-starlit-observatory-et-ultra-mod-manager) (par Kronir : VRAM par application, écritures sur les disques / Write Trails, santé des SSD et widget Stargazer), en le téléchargeant d’abord si nécessaire. Gérez-le dans Paramètres → Outils & Maintenance → **Starlit Observatory**. |
| **Ultra+ Mod Manager** | Ouvre le gestionnaire de mods de l’équipe Ultra+, ou propose de le télécharger et de l’installer. |
| **Vérifié il y a …** | Date de la dernière vérification des mises à jour par RHI. |
| Bouton Actualiser | Rescanne votre bibliothèque, rescanne complètement le jeu sélectionné, récupère les dernières informations de mods et vérifie les mises à jour des composants. Maj + clic pour [actualiser complètement uniquement le jeu sélectionné](#actualiser-complètement-un-jeu). |
| **Tout mettre à jour** | Met à jour les composants installés dans toute votre bibliothèque, avec un compteur des jeux ayant des mises à jour. Survolez-le pour voir chaque jeu et ses mises à jour. Affiche **Tout est à jour** quand il n’y a rien à faire. Voir [Tout mettre à jour](#tout-mettre-à-jour). |
| **Classic+ \| Tabs \| Spotlight** | Change de présentation. |
| **Aide** | Démarrage rapide, Guide, Discord · Wiki RenoDX, Wiki Luma, GitHub RHI, GitHub ReLimiter · Notes de version, Message du jour, Journal des mises à jour, À propos, Faire un don (« Soutenir les auteurs de mods » : les auteurs dont le travail est installé par RHI, avec boutons Ko-fi et Patreon). |
| Engrenage Paramètres | Ouvre la [page Paramètres](#partie-10--la-page-paramètres). Cliquez à nouveau pour revenir. |

Dans une fenêtre étroite, la barre supérieure masque l’heure de dernière vérification et le sous-titre RHI, puis place ses liens dans un menu **Plus**.

Les **Notes de version (Quoi de neuf)** listent chaque version à gauche ; cliquez sur l’une d’elles pour lire ses notes. Après une mise à jour, les notes commencent par ce qui a changé depuis la version que vous aviez. La zone de recherche trouve un mot à travers toutes les versions. La flèche masque la liste des versions, et **+** / **−** modifient la taille du texte.

## Liste des jeux et recherche

La liste de gauche est utilisée par Classic+ et Tabs. Spotlight affiche les mêmes jeux sous forme de couvertures.

- **Zone de recherche** : filtre au fur et à mesure de la saisie, par nom de jeu, boutique, moteur, API graphique, bitness, et nom ou auteur de mod. La recherche par nom fonctionne beaucoup comme celle de Steam :
  - La ponctuation et les espaces sont ignorés : `fear` trouve F.E.A.R., `spiderman` trouve Marvel’s Spider-Man.
  - Mots dans n’importe quel ordre : `batman lego` trouve LEGO Batman.
  - Initiales : `gta`, `rdr2`, `ff7`, `hl2` ; `mw3` trouve Call of Duty: Modern Warfare III.
  - Chiffres romains comme nombres : `gta 3` trouve Grand Theft Auto III.
  - Les petites fautes de frappe passent : `resident eviaa` trouve encore Resident Evil.
  - Les boutiques, moteurs et API ne correspondent qu’aux mots entiers : tapez `steam`, `unreal`, `dx12` ou `vulkan` pour lister ces jeux. Des mots-clés comme `DLSS`, `Génération d’Images`, `32-bit`, `UW Fix` et `Ultra+` fonctionnent aussi. Si RHI est dans une autre langue, les fonctionnalités sont aussi trouvées par leurs noms traduits.
  - **Composants et extras installés** : tapez `OptiScaler`, `ReLimiter`, `RenoDX`, `Luma`, `DOF Fix`, `ReShade`, `Display Commander`, `RE Framework`, `DXVK`, `Gyro4All`, `Rendu Neural` (ou `DLSS 5`), `MFG Unlock`, `Universal MFG`, `BFI`, `RTX Encore`, `DLSS Enabler`, `dgVoodoo2`, `DLSSG for SM86` (ou `20/30 FG`), `ASI Loader` ou `Optimisé` pour lister les jeux qui l’ont installé. Enregistrez-le comme filtre (ci-dessous) si vous l’utilisez souvent.
- **Trier** (le bouton à côté de la zone de recherche, dans toutes les présentations) : **A-Z**, **Dernière partie** (quand vous avez joué au jeu pour la dernière fois depuis Steam, l’avez lancé depuis RHI, ou que RHI a compté son temps de jeu) ou **Plateforme** (groupé par boutique). Une recherche affiche toujours la meilleure correspondance en premier. Dans Spotlight, **Dernière partie** ajoute des en-têtes : **Joué aujourd’hui**, **cette semaine** (les 7 derniers jours), **ce mois-ci** (les 30 derniers jours), **plus tôt** et **Jamais joué**. Les jeux d’autres boutiques que vous n’avez pas lancés depuis RHI peuvent apparaître comme jamais joués, car seul Steam indique à RHI quand vous avez joué.
- Boutons **+** à côté de la zone de recherche :
  - Le **+** vert ajoute un jeu manuellement (voir [Ajouter un jeu manuellement](#ajouter-un-jeu-manuellement)).
  - Un second **+** apparaît pendant la recherche : il enregistre la recherche comme une puce nommée sous Filtres. Cliquez sur la puce pour l’activer/désactiver ; faites un clic droit pour la supprimer.
- **Collections** : vos [collections de jeux](#collections-de-jeux) sous forme de boutons au-dessus de la liste.
- **Tous | Installés | Favoris | Masqués** : choisit une vue. Installés signifie les jeux avec ReShade installé. Les jeux masqués n’apparaissent que sous Masqués.
- **Filtres** : les filtres **Unreal**, **Unity**, **Autre**, **RenoDX** et **Luma** ainsi que vos recherches enregistrées. Affiche **Filtres (N)** lorsqu’au moins un est actif.
- Une ligne de compteurs : jeux affichés, jeux avec ReShade et jeux masqués.
- Chaque ligne affiche l’icône et le nom de la boutique, un **point vert** lorsqu’un composant a une mise à jour, et devient **verte** pendant qu’un jeu lancé via RHI est en cours d’exécution.
- **Double-clic** sur un jeu pour le lancer.
- **Clic droit** sur un jeu pour son menu :
  - **Ouvrir le dossier**, **Favori**, **Masquer** / **Afficher**
  - **Ajouter à une collection**
  - **Mode d’affichage** (lorsque les [modes d’affichage](#modes-daffichage-moniteur--tv) sont activés)
  - **Notes du jeu…**
  - **Illustration** (Spotlight uniquement)
  - **Discussion / Instructions** et **Voir les notes** (lorsque le mod en dispose)
  - **Créer un raccourci bureau**
  - **Lancer en mode sans échec (sans mods)** ([ce que cela fait](#mode-sans-échec-sans-mods))
  - **Désinstaller le jeu…** ([ce que cela fait](#désinstaller-un-jeu))
- **Sélectionner plusieurs jeux** avec Ctrl + clic ou Maj + clic (Classic+ et Tabs), puis clic droit pour les ajouter tous à une collection ou les en retirer.

## La page d’un jeu

### En-tête

- Dans Tabs et Spotlight, ligne par ligne : le nom avec l’étoile **Favori** et l’engrenage **Paramètres du jeu**, les tags, **Optimiser le jeu** / **Captures d’écran** (Captures d’écran uniquement dans Spotlight), le chemin d’installation avec la taille du dossier de jeu complet, **Ouvrir le dossier du jeu** / **Ouvrir le dossier de configuration**, puis les liens. Masquez un jeu depuis son menu clic droit.
- Le nom du jeu, avec l’engrenage **Paramètres du jeu** juste après (voir [ci-dessous](#paramètres-du-jeu-)) et le bouton **Optimiser** (**Optimisé** une fois le jeu optimisé ; voir [Préréglages Optimiser](#préréglages-optimiser)).
- Chemin d’installation, tags de boutique et de moteur, tags d’API graphique et 32/64 bits, et badges d’auteurs de mods (cliquez sur l’un d’eux pour ouvrir la page Ko-fi de l’auteur lorsqu’elle est connue). Une icône de manette à côté de 32 bits / 64 bits signifie que [Gyro4All](#gyro4all-visée-gyroscopique-à-la-manette) est installé. Une API graphique définie manuellement s’affiche comme **(override)**, et un tag **Args de lancement** apparaît lorsque des arguments de lancement sont définis.
- **▶ Lancer**, puis les boutons **HDR** et **RES** (libellés **HDR au lancement** et **Changement de résolution** dans Tabs et Spotlight). Violet signifie activé. Voir [Commutation automatique HDR](#commutation-automatique-hdr).
- Le sélecteur de [mode d’affichage](#modes-daffichage-moniteur--tv), lorsque les modes d’affichage sont activés.
- Boutons de liens, affichés lorsqu’une page existe pour le jeu : Nexus Mods, PCGamingWiki, correctif ultrawide et Ultra+.
- En Classic+ : **Masquer/Afficher**, **Favori**, **Config** (ouvre le dossier de configuration du jeu, lorsque RHI le trouve) et **Parcourir** (ouvre le dossier du jeu).
- Cliquez sur le tag moteur d’un jeu dont la version d’Unreal est incertaine pour basculer entre « Unreal Engine » et « Unreal Engine 5 » (cela contrôle le [DOF Fix](#dof-fix)).

### Sections

En Classic+, la page comporte sept sections :

| Section | Contenu | Couvert dans |
|---|---|---|
| **Composants** | ReShade, mods HDR, DOF Fix et limiteurs de frames | [Partie 4](#partie-4--reshade-et-mods-hdr) |
| **Rendu Neural** | Outils DLSS 5 | [Partie 6](#rendu-neural-dlss-5) |
| **DLSS / Streamline** | Versions DLSS, préréglages et échelle de rendu | [Partie 6](#dlss--streamline) |
| **Paramètres du pilote** | Paramètres du pilote NVIDIA par jeu | [Partie 6](#paramètres-du-pilote) |
| **Expérimental** | Nouvelles fonctionnalités encore en test | [Partie 8](#partie-8--expérimental) |
| **Gestion** | Outils de suppression et de rapport | [Partie 11](#gestion) |
| **Extras** | ASI Loader, OptiScaler, outils de génération d’images, BFI Presenter, HDR Bridge, DXVK et dgVoodoo2 | [Partie 7](#partie-7--extras) |

- Cliquez sur un titre pour replier ou déplier sa section.
- Faites glisser la poignée **≡** pour réordonner les sections.
- Une section repliée affiche un résumé d’une ligne, comme les versions installées.

**Tabs** affiche le même contenu sous forme d’onglets, toujours dans cet ordre : **Vue d’ensemble**, Extras, DLSS / Streamline, Paramètres du pilote, Rendu Neural, Expérimental, Gestion. La Vue d’ensemble contient une carte pour chaque composant et une tuile **En un coup d’œil** pour chaque autre onglet. RHI se souvient de l’onglet sur lequel vous étiez.

**Extras** dispose d’un commutateur **Détaillé | Compact** dans Tabs et Spotlight. Compact n’affiche que le nom, le statut et les boutons de chaque élément ; survolez un nom pour ses détails.

### Menus ⚙ des composants

Chaque ligne de composant a un **⚙** avec les paramètres de ce composant pour ce jeu. En Classic+, il s’ouvre dans une boîte de dialogue, en Tabs juste sous la ligne, et en Spotlight dans le panneau latéral. Appuyez sur **Échap** pour en sortir. Chaque ⚙ se termine par une ligne **Tout mettre à jour** (**Inclure** / **Exclure**) qui décide si Tout mettre à jour touche ce composant dans ce jeu.

## Paramètres du jeu ⚙

L’engrenage à côté du nom d’un jeu, dans chaque présentation. Il contient les paramètres qui s’appliquent uniquement à ce jeu.

| Groupe | Paramètre | Fonction |
|---|---|---|
| **Jeu** | **Nom du jeu** | Tapez un nouveau nom et appuyez sur Entrée. **Réinitialiser** revient au nom détecté. Vos paramètres se déplacent avec le jeu. |
| | **Bitness** | Auto, 32 bits ou 64 bits. Le changer désinstalle d’abord les composants du jeu, afin qu’ils puissent être réinstallés avec les bons fichiers. |
| | **API graphique** | Auto, DirectX8 à DirectX12, Vulkan ou OpenGL. Utilisez-le lorsqu’un jeu prend en charge plusieurs API ou que RHI a détecté la mauvaise. Basculer entre DirectX et Vulkan change la façon dont ReShade est installé. |
| **Lancement** | **Exécutable de lancement** | L’exe à démarrer à la place de celui détecté. **Parcourir** pour le choisir. **Réinitialiser les options de lancement** efface l’exécutable ainsi que les arguments. |
| | **Arguments de lancement** | Arguments de ligne de commande utilisés lorsque vous lancez depuis RHI. S’enregistre lorsque vous appuyez sur Entrée. |
| | **Dossier d’installation** | Affiche le dossier du jeu. **Changer** pointe RHI vers un autre dossier, **Réinitialiser** revient à celui détecté par RHI. Voir [Quand un jeu est déplacé](#quand-un-jeu-est-déplacé). |
| | **Disposition d’affichage au lancement** | Quels écrans sont allumés pendant que ce jeu tourne, ou **Suivre les Paramètres**. Voir [Disposition d’affichage au lancement](#disposition-daffichage-au-lancement). |
| | **Bloquer les mises à jour Steam** | Jeux Steam uniquement. Passe le manifeste d’application Steam du jeu en lecture seule afin que Steam ne puisse pas le mettre à jour, ce qui maintient les mods fonctionnels jusqu’à ce qu’ils soient mis à jour. Désactivez-le pour autoriser à nouveau les mises à jour Steam. |
| **Superposition et affichage** | **Superposition de RHI** | Désactive la [superposition de RHI](#superposition-de-rhi) pour ce jeu. Son raccourci clavier passe alors au jeu. |
| | **Modes d’affichage** | **Choisir...** ouvre les paramètres de [mode d’affichage](#modes-daffichage-moniteur--tv) de ce jeu. |
| **Réinitialiser** | **Réinitialiser les paramètres de ce jeu** | Cliquez deux fois sur **Réinitialiser**. Réinitialise le nom, la bitness, l’API graphique, le canal ReShade, les shaders et extensions, les noms de DLL, les options de lancement, les choix Tout mettre à jour, DXVK, les préréglages DLSS et Rendu Neural et le mode d’affichage, remet les boutons HDR et RES à ce que disent les Paramètres, et réactive la superposition. Les jeux Vulkan partagent un seul ReShade, donc réinitialiser le canal ReShade de l’un le modifie pour tous. Votre dossier de captures d’écran n’est pas affecté. |

## Présentation Spotlight

Spotlight est construite autour du jeu que vous avez sélectionné.

- **Bannière** : l’illustration du jeu en haut, avec son nom, tags, liens, bouton Lancer et les bascules HDR / Résolution. Avec les [succès](#succès) activés, votre progression et vos déblocages récents s’affichent sous le bouton Lancer. L’épingle à cet endroit les déplace dans une [carte propre](#succès).
- **Boutons à côté du nom du jeu** : le bouton image ouvre les [captures d’écran](#captures-décran) du jeu, et l’engrenage ouvre les [Paramètres du jeu](#paramètres-du-jeu-).
- **Étagère de couvertures** : vos jeux sous forme de rangée de couvertures (ou d’une grille, avec la liste sur le côté), avec la zone de recherche, vos collections, le bouton de filtres et le sélecteur Tous / Installés / Favoris / Masqués. Faites défiler avec la molette de la souris, ou maintenez le bouton gauche et faites glisser. Cliquez sur une couverture pour sélectionner le jeu, double-cliquez pour le lancer, faites un clic droit pour le menu du jeu. Un jeu avec une mise à jour affiche une étiquette violette **Mettre à jour**.
- **Filtres** : le bouton à côté du sélecteur de vue ouvre les filtres moteur, mod et recherches enregistrées dans une petite fenêtre contextuelle. Cochez **Toujours afficher les filtres** pour garder les puces de filtres sur la page à la place.
- **Options de la liste de jeux** (l’engrenage près des compteurs de jeux) :
  - **Liste des jeux** : au-dessus, en dessous, à gauche ou à droite de la page du jeu. La zone de recherche, les filtres et les collections se déplacent avec. **Sur la page (déplaçable)** transforme la liste en boîte sur la page comme les cartes : déplacez-la et dimensionnez-la dans [Modifier la mise en page](#modifier-la-mise-en-page), par exemple sous une bannière qui s’étend sur toute la fenêtre.
  - **Page du jeu** : centrée, à gauche ou à droite. Affichée lorsque la liste est à gauche ou à droite.
  - **Taille des couvertures** : Petite, Moyenne ou Grande.
  - **Panneau coulissant** : arrive de la gauche ou de la droite.
  - **Cartes** : garder quelque chose d’affiché en permanence sur la page du jeu (Durée de vie, Activité de jeu, Captures d’écran, Actualités, Notes, Changements récents, À propos du jeu, Succès, Console).
  - **Arrière-plan et transparence** (via **Paramètres de Spotlight**) : choisissez **Débordement de l’arrière-plan** (prolonge la bannière du jeu derrière la fenêtre), **Arrière-plan plein écran** (une seule image continue, sans contour autour de la bannière) ou **Image personnalisée** (n’importe quel JPG, PNG, WebP ou BMP de votre PC, avec une option pour masquer la bannière). Réglez la **Luminosité des illustrations** et l’**Opacité des cartes**, rendez translucides les barres supérieure et inférieure ou les panneaux latéraux coulissants, ou activez **Masquer les barres de défilement**.
  - **Modifier la mise en page** : déplacer, redimensionner et masquer les sections de la page, ou choisir **Déplacer l’arrière-plan** pour faire glisser l’illustration d’arrière-plan de chaque jeu et zoomer avec la molette (double-clic pour réinitialiser). Voir [Modifier la mise en page](#modifier-la-mise-en-page).
  - **Pas d’arrière-plan** : donne à la liste la couleur de la page au lieu de son propre panneau.
  - **Mises en page enregistrées** : **Enregistrer la mise en page actuelle...** conserve l’ensemble de la disposition sous un nom. Choisissez une mise en page enregistrée pour y revenir, ou supprimez-en une avec **Supprimer la mise en page**.
- **Ce qui est installé** : une tuile pour ReShade, le mod HDR, RE Framework, DOF Fix et le limiteur de frames, avec leurs versions. Cliquez sur **Afficher les boutons** (ou sur **Vue compacte** pour revenir en arrière) directement dans l’en-tête de la section pour afficher ou masquer les cartes de composants complètes, avec leurs boutons Installer, Info et ⚙, directement sur la page.
- **Optimiser ce jeu** : six tuiles, trois par rangée (Extras, DLSS / Streamline et Paramètres du pilote, puis Rendu Neural, Expérimental et Gestion), chacune avec son résumé. Cliquez sur l’une d’elles et elle glisse depuis le côté.
- **Panneau latéral** : les flèches en haut (ou les touches **Gauche** / **Droite**) passent à la section précédente ou suivante sans le fermer. **Échap** en sort. Faites glisser le bord du panneau pour l’élargir ou le rétrécir (double-clic pour réinitialiser). Le ⚙ d’un composant s’ouvre dans le même panneau, avec un bouton Retour. Cliquez à l’extérieur ou sur ✕ pour fermer.
- **Redimensionnement** : faites glisser le bord inférieur de la bannière, ou le bord de la bande de couvertures, pour changer leur taille. Avec la liste à gauche ou à droite, faire glisser son bord affiche plus ou moins de jeux côte à côte, et les couvertures gardent leur taille. Dans une fenêtre étroite, RHI en affiche moins pour que la page du jeu garde assez de place. Double-cliquez sur un bord pour le réinitialiser. **Ctrl** + molette de la souris agrandit ou réduit la partie sous la souris : voir [Tailles](#tailles).
- **Cartes** : une carte reste ouverte sur la page du jeu, avec son propre défilement et sa taille. Les nouvelles commencent dans une colonne à droite ; avec [Modifier la mise en page](#modifier-la-mise-en-page), vous pouvez les placer n’importe où et changer leur largeur et hauteur. Dans une fenêtre étroite, elles passent sous les tuiles Optimiser.
  - **Durée de vie** : combien de temps durent l’histoire principale, l’histoire avec extras et le 100 %, et la progression de votre propre temps de jeu vers le palier suivant. Les temps sont des moyennes de ce que les joueurs ont saisi sur IGDB ; la carte indique combien de joueurs ont contribué, et un jeu avec peu de données peut être imprécis. RHI télécharge la liste une fois par jour tant que la carte est activée. Votre temps de jeu est celui de Steam, ou le compte propre de RHI pour les autres boutiques. **Rechercher sur HowLongToBeat** ouvre une recherche dans votre navigateur.
  - **Activité de jeu** : quand vous avez joué pour la dernière fois, pour combien de temps au total, un graphique des 30 derniers jours ou 12 mois, et vos dix dernières sessions avec leurs heures. Survolez une barre pour l’heure exacte. RHI compte pendant que le jeu est au premier plan et que RHI est ouvert ou dans la barre système ; une pause de plus de 15 minutes démarre une nouvelle session. Les jeux Steam joués alors que RHI n’était pas en cours d’exécution apparaissent comme **Depuis Steam** : la durée vient du total Steam, les heures exactes ne sont donc pas connues. Rien d’antérieur à cette version ne peut être affiché.
  - **Changements récents** : composants installés, mis à jour ou retirés pour ce jeu, fichiers DLSS et Streamline modifiés, et mises à jour du jeu lui-même, avec l’ancienne et la nouvelle version. RHI vérifie une fois par minute, donc peu importe comment un fichier a changé. Les mises à jour du jeu sont détectées pour les jeux Steam, Epic, GOG et Xbox.
  - **Actualités** : les 20 derniers messages du jeu depuis Steam. Cliquez sur l’un d’eux pour le lire dans votre navigateur ; les messages avec notes de version sont marqués **Mise à jour du jeu**. Pour un jeu d’une autre boutique, RHI cherche le même nom sur Steam, donc un jeu qui n’est pas sur Steam n’a pas d’actualités.
  - **Notes** : vos propres notes pour le jeu, les mêmes que dans la superposition de RHI et **Notes du jeu…** dans le menu du jeu. Elles se sauvegardent au fur et à mesure de la saisie.
  - **À propos du jeu** : description, date de sortie, développeur, éditeur, genres, avis Steam et score Metacritic, avec liens vers la page Steam et le site du jeu. Depuis Steam, dans la langue de RHI lorsque Steam en dispose.
  - **Captures d’écran** : les plus récentes captures d’écran du jeu, avec leur nombre. Cliquez sur l’une d’elles pour l’ouvrir, ou faites un clic droit pour la définir comme bannière, copier, afficher dans son dossier ou la supprimer. Les nouvelles apparaissent d’elles-mêmes. Elle montre une ou deux rangées des plus récentes ; en tant que dernière carte dans une colonne étroite, ou avec une hauteur que vous fixez, elle en montre plus et défile. **Tout afficher** ouvre le panneau **Captures d’écran**, où vous pouvez aussi choisir un autre dossier pour le jeu.

### Modifier la mise en page

Choisissez **Modifier la mise en page** dans l’engrenage de la liste des jeux. Chaque section de la page reçoit un contour : la bannière, **Ce qui est installé**, **Optimiser ce jeu** et les cartes que vous avez activées.

- **Déplacer** : faites glisser une section n’importe où sur son contour, bannière comprise. Une ligne ou une zone ombrée montre où elle ira.
  - **Au-dessus ou en dessous** d’une autre section : déposez-la sur la moitié supérieure ou inférieure de celle-ci. Elle prend la même largeur.
  - **À côté d’une section** : déposez-la sur la partie gauche ou droite de celle-ci. Seule cette section fait de la place.
  - **Une colonne à part**, du haut de la page au bas : déposez-la tout à gauche ou à droite d’une colonne, ou au-delà du bord de la page. Tout le reste fait de la place. C’est ainsi que vous obtenez des cartes des deux côtés avec la page au milieu.
  - **Dans un espace libre** : elle prend cet espace, et rien d’autre ne change.
- **Taille** : faites glisser la ligne à côté d’une section pour changer sa largeur. Avec de l’espace libre à côté, seule cette section change, vous pouvez donc aussi l’étirer sous une colonne plus courte. Entre deux colonnes, toute la ligne bouge ; maintenez **Maj** pour ne déplacer que la partie à côté de cette section. La ligne sous la bannière ou une carte change la hauteur (**Durée de vie** est aussi haute que son contenu), et la ligne à l’extérieur de la page change la largeur de la page. Double-cliquez sur une ligne de hauteur ou de page pour revenir en mode automatique.
  - Une hauteur s’aligne sur le bas de la fenêtre et sur la fin des sections à côté, pour remplir facilement la fenêtre sans barre de défilement.
  - Sans hauteur propre, les longues listes comme Succès et Actualités utilisent l’espace restant.
- **Masquer** : ✕ sur une section. **Ajouter une section** dans la barre en bas la ramène. Tant qu’elle est masquée, les sections à côté utilisent son espace. La bannière ne peut pas être masquée, car elle contient le bouton Lancer.
- **Annuler** annule une modification à la fois, **Réinitialiser la mise en page** remet tout où c’était, et **Terminé** (ou **Échap**) termine. Les changements sont sauvegardés au fur et à mesure. Si la barre gêne, faites-la glisser ailleurs.
- **Manette** : la croix directionnelle passe de section en section. **A** en prend une, la croix directionnelle parcourt les emplacements et **A** la pose (**B** annule). **LB** / **RB** changent la largeur, **LT** / **RT** la hauteur, **X** masque, **Y** annule et **B** termine.
- **Clavier** : touches fléchées, **Entrée** pour prendre et poser, **Suppr** pour masquer, **Ctrl + Z** pour annuler.

La mise en page s’applique à tous les jeux. Lorsque la fenêtre est trop étroite pour des sections côte à côte, elles s’affichent les unes sous les autres, la colonne de la bannière en premier, jusqu’à ce qu’il y ait à nouveau de la place. Jusque-là, vous ne pouvez déplacer les sections qu’au-dessus ou en dessous les unes des autres.

### Illustrations

RHI choisit la première de celles-ci qui existe pour chaque jeu :

1. Une image que vous avez choisie vous-même.
2. La couverture et la bannière que vous avez définies pour le jeu dans votre bibliothèque Steam (y compris les jeux non-Steam ajoutés à Steam).
3. L’illustration du magasin Steam.
4. L’image la mieux notée sur SteamGridDB (nécessite votre propre clé d’API gratuite).

Pour choisir la vôtre :

1. Faites un clic droit sur une couverture ou sur la bannière et ouvrez **Illustration**.
2. Choisissez **Définir une couverture personnalisée...** ou **Définir une bannière personnalisée...** pour utiliser un fichier image, ou **Parcourir les couvertures...** / **Parcourir les bannières...** pour en choisir une depuis SteamGridDB.
3. **Utiliser la couverture Steam** / **Utiliser la bannière Steam** remet celle de Steam.

Pour SteamGridDB, obtenez une clé gratuite et collez-la dans Paramètres → Comptes & Données → **Illustrations** → **Clé d’API SteamGridDB**. Les deux sources d’illustrations peuvent être désactivées dans la même carte.

## Collections de jeux

Les collections sont vos propres listes de jeux, comme Courses ou Souls-like. Elles fonctionnent dans chaque présentation, et un jeu peut appartenir à autant de collections que vous le souhaitez.

**Ajouter un jeu à une collection**

1. Faites un clic droit sur le jeu (X sur une manette) et choisissez **Ajouter à une collection**.
2. Cochez une collection, ou choisissez **Nouvelle collection…**.

**Afficher une collection** : vos collections sont des boutons au-dessus de la liste des jeux (à côté de la zone de recherche dans Spotlight). Cliquez sur l’une d’elles pour n’afficher que ses jeux ; cliquez à nouveau pour tout afficher.

**Gérer les collections** : cliquez sur **Gérer** (après **+ Collection**), ou faites un clic droit sur une collection. Dans la fenêtre :

- À gauche : **Nouveau**, **Renommer**, **Monter**, **Descendre** et **Supprimer**. Supprimer une collection ne retire jamais aucun jeu.
- À droite : cochez les jeux à inclure ou exclure, avec une zone de recherche et un commutateur **Dans la collection** / **Tous les jeux**. **Tout ajouter** et **Tout retirer** s’appliquent à tout ce que la recherche trouve.
- Les jeux que RHI ne trouve plus sont listés afin que vous puissiez les ranger.

**Plusieurs jeux à la fois** (Classic+ et Tabs) : sélectionnez-les avec Ctrl + clic ou Maj + clic, faites un clic droit sur l’un d’eux, puis **Ajouter à une collection** ou **Retirer de la collection**.

## Prise en charge des manettes

Dans Spotlight, vous pouvez utiliser une manette Xbox, PlayStation ou Steam. Les manettes PlayStation (DualShock 4, DualSense et DualSense Edge, en USB ou Bluetooth) fonctionnent sans rien installer de plus. Les manettes Steam fonctionnent en USB ou avec le dongle sans fil ; cela reste un travail en cours.

| Bouton | Fonction |
|---|---|
| Croix directionnelle / stick gauche | Se déplacer |
| A (✕) | Sélectionner. Sur une couverture, passe à son bouton Lancer |
| B (○) | Retour : ferme un menu, liste déroulante, dialogue, le panneau latéral ou les Paramètres |
| Y (△) | Lancer le jeu |
| X (□) | Ouvrir le menu du jeu (sur un bouton de collection : le menu de la collection) |
| LB / RB (L1 / R1) | Jeu précédent / suivant. Dans le panneau latéral ou les Paramètres, section précédente / suivante |
| LT / RT (L2 / R2) | Passer 10 jeux en arrière / en avant (maintenir pour continuer) |
| View (Share / Create) | Ouvrir ou fermer les Filtres |
| Menu (Options) | Ouvrir ou fermer les Paramètres |
| Stick droit | Défiler |
| Clic stick gauche | Basculer entre Tous, Installés et Favoris |
| Clic stick droit | Sur la liste de jeux avec collections : la collection suivante. Sinon : retour à la couverture du jeu |

- L’élément ciblé reçoit un contour bleu, et des indices de boutons dans la barre inférieure indiquent ce que fait chaque bouton là où vous êtes.
- Les listes déroulantes s’ouvrent sur le choix actuel ; A sélectionne, B ferme sans rien changer. Gauche et Droite modifient un curseur. Les zones de texte ne peuvent pas être saisies avec la manette.
- Lorsqu’un jeu que vous avez démarré depuis RHI se ferme, RHI revient au premier plan avec la couverture du jeu sélectionnée.
- La manette ne fonctionne que tant que RHI est la fenêtre active, afin qu’elle ne fasse rien dans RHI pendant que vous jouez.
- Désactivez-la dans Paramètres → Général → Windows et mode administrateur → **Prise en charge des manettes**.

## Couleurs et tailles

Tout se trouve dans Paramètres → Général → **Langue et apparence**.

**Thème de couleur** : choisissez **Par défaut**, **OLED Black**, **Midnight Blue**, **Ember**, **Forest**, **Kiro**, **Slate**, **Contraste élevé** ou **Adapté aux daltoniens**. RHI change de couleur immédiatement. Adapté aux daltoniens remplace les couleurs de statut vert, violet, ambre et rouge par du bleu, rose, jaune et orange.

**Vos propres couleurs** :

1. Réglez **Thème** sur **Personnalisé**.
2. Cliquez sur **Partir d’un thème...** pour commencer à partir d’un thème intégré.
3. Modifiez les couleurs sous **Apparence** (arrière-plan, panneaux, texte, accent, boutons) et **Couleurs de statut** (installé, mise à jour disponible, avertissement, erreur). Un petit aperçu d’une page de jeu montre le résultat, et RHI vous avertit si le texte serait difficile à lire.
4. **Partager le thème** copie votre thème sous forme de ligne de texte (`RHI-THEME:...`). **Importer un thème...** applique un code partagé par quelqu’un. **Réinitialiser par défaut** annule vos modifications.
5. **Enregistrer le thème...** conserve vos couleurs sous un nom. Les codes importés sont aussi enregistrés (nommez-les dans **Importer un thème...**, ou décochez **Ajouter aux thèmes enregistrés**). Les thèmes enregistrés apparaissent dans la liste **Thème** après ceux intégrés et dans **Partir d’un thème...**, et la liste **Thèmes enregistrés** sous les boutons vous permet d’utiliser, renommer ou supprimer chacun d’eux.

### Tailles

Chacune de 50 % à 200 % par pas de 5 % :

- **Taille de l’interface** : rend tout dans RHI plus petit ou plus grand sans changer la mise à l’échelle de Windows, pour les TV et les écrans haute densité. Vous pouvez aussi maintenir **Ctrl + Maj** et tourner la molette de la souris.
- **Taille de la barre supérieure** : la barre supérieure seule. Vous pouvez aussi faire glisser son bord inférieur.
- **Barre supérieure dans la barre de titre** : place la barre supérieure là où se trouvait la barre de titre de Windows, si bien que la fenêtre gagne une rangée de hauteur. Les boutons Réduire, Agrandir et Fermer de Windows restent en haut à droite ; faites glisser l’espace vide de la barre pour déplacer la fenêtre. Désactivé par défaut.
- **Taille de la liste des jeux** (Classic+ et Tabs) : le texte, les lignes et la largeur de la liste ensemble. Vous pouvez aussi faire glisser son bord droit.

Double-cliquez sur un bord pour réinitialiser sa taille.

Vous pouvez aussi redimensionner chaque partie individuellement avec la souris : maintenez **Ctrl** et tournez la molette de la souris au-dessus de la liste des jeux, de la page du jeu, du panneau coulissant de Spotlight, d’une carte, de la barre supérieure, de la barre inférieure ou des Paramètres. Seule cette partie change, et RHI la mémorise. La page du jeu a sa propre taille dans chaque présentation. **Ctrl + 0** remet la partie sous la souris à 100 %, et **Réinitialiser toutes les tailles** (Paramètres → Général → **Langue et apparence**) remet tout à zéro.

## Langue

RHI peut s’afficher en **English**, **العربية** (arabe), **Deutsch** (allemand), **Español** (espagnol), **Français** (français), **Malti** (maltais), **Polski** (polonais), **Português (Brasil)** (portugais brésilien), **Русский** (russe), **Scots** et **简体中文** (chinois simplifié). Choisissez-en une dans Paramètres → Général → **Langue et apparence**, ou sur l’écran de premier lancement ; RHI redémarre une fois. Si vous n’en avez jamais choisi une, RHI suit la langue de votre Windows.

- Changer de langue ne modifie jamais la configuration de vos jeux.
- Les noms de jeux et de mods, la FAQ, les journaux, Copier le rapport et les textes issus des données en ligne de RHI restent en anglais, et tout ce qui n’est pas encore traduit s’affiche en anglais.
- Les langues se mettent à jour d’elles-mêmes : les nouvelles langues et les correctifs sont téléchargés depuis GitHub sans mise à jour de RHI. Une nouvelle langue apparaît immédiatement dans la liste ; les modifications apportées à celle que vous utilisez s’affichent dès le démarrage suivant.
- **Aide → Guide** ouvre ce guide en français lorsque RHI est en français, et en anglais sinon.
- **Traduire RHI** : une langue est un seul fichier texte, créé dans votre navigateur web sur GitHub. Placez votre fichier dans le dossier `Languages` de RHI (`%LOCALAPPDATA%\RHI\Languages`) pour l’essayer d’abord. Voir [docs/translating.md](../translating.md). Les traducteurs sont crédités sur la page À propos.

## Barre d’état

- **Gauche** : ce que RHI est en train de faire, ou la date de la dernière vérification des mises à jour et de la prochaine.
- **Centre** : un rappel anti-cheat (les indices de manette prennent sa place pendant que vous utilisez une manette).
- **Droite** :
  - **N nouveaux jeux trouvés dans vos dossiers personnalisés · Examiner**, lorsque RHI a trouvé des jeux dans vos [dossiers de jeux personnalisés](#dossiers-de-jeux-personnalisés).
  - **Console** : ouvre la Console intégrée (**Ctrl + `**), où vous pouvez filtrer et rechercher dans les 2 000 dernières lignes du journal (ou les **Erreurs et avertissements**) et exécuter des commandes `RHI.Cli` directement ou à partir de listes déroulantes.
  - Le **numéro de version**. Cliquez dessus pour vérifier une mise à jour de l’application.
  - **Notes de version**, **MOTD** (réaffiche le message du jour) et **Mises à jour** (un historique daté de chaque mise à jour de composant, avec anciennes → nouvelles versions, ainsi que toute [publication retirée](#lorsquun-auteur-retire-une-publication)).

## Retour, Avant et clavier

- **Retour / Avant** : les boutons Retour et Avant de votre souris, ou **Alt+Gauche** / **Alt+Droite**, naviguent entre les pages, les jeux, les sections de Tabs, les panneaux Spotlight et les sections des Paramètres, comme un navigateur web.
- **Échap** sort des panneaux de paramètres ⚙ et du panneau latéral de Spotlight.
- **Gauche** / **Droite** passent d’une section Spotlight à l’autre.
- Cliquez à l’extérieur de toute boîte de dialogue pouvant être fermée (ou appuyez sur le bouton Retour de la souris) pour la fermer.

---

# Partie 3 : Votre bibliothèque de jeux

## Boutiques prises en charge

| Boutique | Comment elle est détectée |
|---|---|
| Steam | `libraryfolders.vdf` et les manifests d’application dans chaque dossier de bibliothèque |
| Epic Games | Les manifests et la liste d’installations du launcher |
| GOG | Registre |
| EA App | Enregistrements d’installation |
| Ubisoft Connect | Registre et dossiers d’installation. Les jeux Ubisoft utilisent le nom de leur dossier (par exemple `Watch_Dogs2`) |
| Xbox / Game Pass | Les jeux listés par l’application Xbox |
| Battle.net | Enregistrements d’installation |
| Rockstar | Enregistrements d’installation |

Les outils, bandes originales et DLC Steam, ainsi que les packages Xbox optionnels, ne sont pas listés comme des jeux.

Chaque lancement affiche d’abord votre bibliothèque enregistrée, puis rescanne les boutiques et fusionne les nouveaux jeux. Les jeux qui disparaissent d’un scan (par exemple sur un lecteur déconnecté) restent dans la liste. Si une boutique échoue, les autres sont tout de même scannées.

## Détection du moteur

RHI identifie le moteur à partir des fichiers du jeu :

- **Unreal Engine** : disposition de dossiers UE4/UE5, avec la version lue dans les fichiers du jeu lorsque c’est possible. Les jeux UE1 à UE3 s’affichent comme **Unreal (Legacy)**.
- **Unity** : `UnityPlayer.dll` et les dossiers de données Unity.
- **RE Engine** : les fichiers de données RE Engine.
- **Autre** : tout le reste. RHI utilise ensuite les données PCGamingWiki ou son manifeste distant pour identifier le moteur lorsque c’est possible (Frostbite, REDengine, Source, etc.).

## Détection de l’API graphique

RHI lit l’exécutable de chaque jeu pour trouver son API graphique et sa bitness. Tags : **DX8**, **DX9**, **DX10**, **DX11**, **DX12**, **VLK** (Vulkan) et **OGL** (OpenGL), combinés lorsqu’un jeu en utilise plusieurs (`DX11/12`). Les jeux Unity sont lus depuis leur fichier `boot.config`. Lorsque l’exécutable ne peut pas être lu, RHI utilise les données PCGamingWiki, et lorsque PCGamingWiki ne liste que Vulkan ou uniquement OpenGL pour un jeu, cela l’emporte sur ce que disent les fichiers (un programme auxiliaire peut faire paraître un jeu Vulkan comme DirectX 12).

L’API détermine le nom de fichier ReShade, si DXVK et Luma générique sont proposés, et quelles méthodes de Rendu Neural conviennent au jeu. Si elle est incorrecte, définissez **API graphique** dans les [Paramètres du jeu ⚙](#paramètres-du-jeu-).

## Ajouter un jeu manuellement

1. Cliquez sur le **+** vert à côté de la zone de recherche et choisissez l’`.exe` du jeu. Ou faites glisser l’`.exe` sur la fenêtre.
2. Donnez-lui un nom et cliquez sur **Ajouter le jeu**.

Les jeux ajoutés manuellement affichent la boutique **Manuel**. Le nouveau jeu s’ouvre immédiatement.

## Dossiers de jeux personnalisés

Pour les jeux sans DRM et autres jeux hors boutique, indiquez à RHI où vous les conservez.

1. Ouvrez Paramètres → Outils & Maintenance → **Bibliothèque de jeux**.
2. Cliquez sur **Ajouter un dossier** et choisissez le dossier où vous conservez vos jeux. Chaque dossier à l’intérieur est traité comme un jeu. Vous pouvez aussi ajouter le dossier d’un jeu unique.
3. Lorsque RHI trouve de nouveaux jeux, **N nouveaux jeux trouvés dans vos dossiers personnalisés · Examiner** apparaît dans la barre d’état. Cliquez sur **Examiner**.
4. Cochez les jeux à ajouter, corrigez les noms et vérifiez l’exe. RHI choisit l’exe le plus probable et indique **Vérifier l’exe** lorsque plusieurs ressemblent au jeu.
5. Cliquez sur **Ajouter la sélection**. **Ignorer la sélection** empêche ces jeux d’être proposés à nouveau ; **Pas maintenant** ferme la liste.

RHI vérifie ces dossiers au démarrage, lors de l’actualisation et lorsque vous cliquez sur **Scanner maintenant**. Les jeux ne sont jamais ajoutés sans vous le demander. **Oublier les jeux ignorés** permet aux jeux ignorés d’être proposés à nouveau.

## Retirer un jeu de RHI

**Gestion → Retirer de RHI** retire un jeu de toutes les listes, y compris Masqués, et il ne revient pas lorsque RHI scanne vos jeux.

- Si des composants sont installés, cochez **Désinstaller également tous les composants gérés par RHI du dossier du jeu** pour les supprimer. Sinon, ils restent dans le dossier du jeu et RHI cesse de les mettre à jour.
- Pour faire revenir un jeu : Paramètres → Outils & Maintenance → **Bibliothèque de jeux** → **Jeux retirés**, puis **Restaurer**.
- Un jeu que vous avez ajouté vous-même est supprimé à la place ; ajoutez-le à nouveau pour le retrouver.

## Désinstaller un jeu

Faites un clic droit sur un jeu et choisissez **Désinstaller le jeu…** pour désinstaller le jeu lui-même.

**Jeux Steam** : RHI s’occupe de tout. Il ferme Steam s’il est ouvert, désinstalle les composants du jeu, déplace tout le dossier du jeu (avec les mods, captures d’écran et sauvegardes qui s’y trouvent) vers la Corbeille et rouvre Steam. Videz la Corbeille pour libérer l’espace ; Windows demande confirmation d’abord si le dossier est trop volumineux pour celle-ci. Cochez **Laisser Steam le désinstaller à la place** pour utiliser la désinstallation propre à Steam. RHI laisse également Steam s’en charger lorsqu’un jeu Steam est en cours d’exécution, ou lorsque deux jeux partagent un même dossier.

**Autres boutiques** :

1. RHI montre ce qui va se passer. **Supprimer ce qu’il reste dans le dossier du jeu** est coché ; décochez-le pour conserver les mods, captures d’écran et sauvegardes qui y sont stockés.
2. Les jeux GOG et Xbox sont désinstallés immédiatement. Pour Epic, EA App, Ubisoft Connect, Battle.net et Rockstar, la boutique ou le programme de désinstallation du jeu s’ouvre et vous demande de confirmer. Si vous annulez là-bas, rien ne change dans RHI.
3. Une fois le jeu supprimé, RHI désinstalle ses composants, retire le jeu de la liste et déplace ce qu’il reste du dossier vers la Corbeille.

- Gardez RHI ouvert jusqu’à ce que ce soit terminé. RHI attend jusqu’à 30 minutes ; faites un clic droit sur le jeu et choisissez **Arrêter d’attendre la désinstallation** pour y mettre fin plus tôt.
- Le dossier est conservé si un autre jeu l’utilise, ou si les fichiers du jeu sont toujours présents.
- Vos paramètres et notes RHI pour le jeu sont conservés au cas où vous le réinstalleriez.

## Renommer, masquer et favoris

- **Renommer** : [Paramètres du jeu ⚙](#paramètres-du-jeu-) → **Nom du jeu**, puis appuyez sur Entrée. Vos paramètres se déplacent avec le jeu.
- **Masquer** et **Favori** : menu clic droit, ou les boutons de l’en-tête (Masquer : Classic+ uniquement). Enregistré par jeu et par boutique.
- Certains dossiers multi-jeux sont scindés en entrées distinctes par le manifeste distant de RHI.

## Quand un jeu est déplacé

- **Dossier d’installation** dans les paramètres du jeu (⚙ à côté de son nom) pointe RHI vers le bon dossier avec **Changer**. **Réinitialiser** revient à celui détecté par RHI.
- Après l’un ou l’autre, RHI propose de déplacer les mods, paramètres et préréglages du jeu vers le nouveau dossier. Lorsque RHI corrige un dossier lui-même, il les déplace automatiquement. Rien n’est déplacé pendant que le jeu est en cours d’exécution.
- **Les jeux Game Pass** installés dans un dossier de jeux Xbox (le dossier par défaut de l’application Xbox) utilisent ce dossier, qui ne change pas lors des mises à jour du jeu, de sorte que les mods installés restent reconnus. RHI ne peut pas écrire dans `C:\Program Files\WindowsApps\`.

## Actualiser complètement un jeu

Lorsqu’un seul jeu semble incorrect (un composant affiché comme installé alors qu’il ne l’est pas, ou un mauvais moteur, API graphique ou fichiers DLSS), sélectionnez-le, maintenez **Maj** et cliquez sur le bouton Actualiser. Après confirmation, RHI :

- oublie tout ce qu’il a mémorisé sur le dossier du jeu et recherche le dossier à nouveau,
- détecte à nouveau son moteur, son API graphique et ses fichiers DLSS / Streamline,
- vérifie chaque composant affiché comme installé, et efface ceux dont les fichiers ont disparu,
- remet en place les shaders et extensions du jeu qui manquent.

Rien n’est désinstallé, les paramètres et mods du jeu sont conservés, et vos autres jeux ne sont pas touchés. La barre inférieure indique ensuite ce qui a changé. Fermez d’abord le jeu s’il est en cours d’exécution.

---

# Partie 4 : ReShade et mods HDR

## Préréglages Optimiser

**Optimiser** configure un jeu en un clic. C’est le bouton à côté du nom du jeu, dans chaque présentation.

1. Cliquez sur **Optimiser**. Lorsque plusieurs préréglages sont affichés, un menu s’ouvre pour en choisir un.
2. RHI montre ce que le préréglage va faire dans ce jeu, et ce qu’il ignore et pourquoi (aucun mod RenoDX pour le jeu, aucun fichier DLSS, déjà installé...).
3. Confirmez, et RHI installe et applique tout ce qui figure dans le préréglage. Le bouton affiche maintenant **Optimisé**.

**Le mettre à jour** : après avoir modifié un préréglage, cliquez sur **Optimisé** sur un jeu optimisé avec celui-ci. Lorsque le jeu ne correspond plus au préréglage, RHI liste les différences et propose **Mettre à jour**, qui ne s’applique qu’à celles-ci. Il propose également des fichiers DLSS plus récents lorsque le préréglage utilise Dernière.

**L’annuler** : cliquez sur **Optimisé** et choisissez **Retirer l’optimisation**. RHI retire uniquement ce qu’Optimiser a ajouté et remet en place les fichiers DLSS et les paramètres NVIDIA qu’il a modifiés. Tout ce que vous avez installé vous-même reste en place.

**RHI Tuned**, le préréglage fourni avec RHI : ReShade, RenoDX, ReLimiter, les fichiers DLSS (Super Resolution, Ray Reconstruction, Génération d’images) et Streamline les plus récents, les préréglages DLSS M (Super Resolution), F (Ray Reconstruction) et B (Génération d’images), et DOF Fix sur les jeux Unreal Engine éligibles.

**Vos propres préréglages** : Paramètres → Lancement & préréglages → **Préréglages Optimiser**. Un préréglage peut inclure :

- ReShade, un mod HDR (RenoDX, Luma, ou RenoDX avec Luma pour les jeux sans mod RenoDX) et un limiteur de frames (ReLimiter ou Display Commander) ;
- **DOF Fix** sur les jeux Unreal Engine éligibles ;
- n’importe lequel des Extras, avec le nom de DLL, la variante DXVK ou la version de dgVoodoo2 à utiliser ;
- une méthode de Rendu Neural, ou **Auto** (GITC Uplift) ;
- les versions DLSS et Streamline (ou vos propres fichiers depuis le dossier Custom de RHI, ou le Remplacement NVIDIA pour DLSS), les préréglages DLSS et l’échelle de rendu ;
- chaque paramètre du pilote issu de la section Paramètres du pilote d’un jeu, y compris la **Génération multi-images (RTX 50)** : Mode Gén. d’images, Nombre d’images (Fixe), Nombre max. d’images dynamique et IPS cible dynamique. La Limite d’IPS et l’IPS cible dynamique ont les mêmes plafonds VRR que la page du jeu, plus **Personnalisé...** (20-1000).

Les préréglages se modifient avec **Modifier...**, et le menu **⋯** permet de les renommer, déplacer, masquer et supprimer (RHI Tuned peut être réinitialisé à la place). La même carte permet de désactiver le bouton Optimiser. Tapez `Optimisé` dans la zone de recherche pour lister les jeux que vous avez optimisés.

## Composants

La section **Composants** liste, dans l’ordre :

- **RE Framework** (jeux RE Engine uniquement)
- **ReShade**
- **Mods HDR** : **RenoDX HDR** et **Luma** (lorsqu’un mod Luma existe)
- **Recommandé** : **DOF Fix** (jeux Unreal Engine 5 éligibles)
- **Limiteurs de frames — Choisissez-en un** : **ReLimiter** et **Display Commander**

### Contrôles des lignes

Chaque ligne dispose d’une étiquette de statut, de **Info**, d’un bouton d’installation, de **⚙** (paramètres) et de **✕** (désinstaller).

- **Statut** : la version installée en vert (cliquez dessus pour ouvrir la page de publication), un **Mettre à jour** violet lorsqu’une mise à jour est disponible, ou **Prêt** lorsqu’il n’est pas installé. Les choix effectués pour le composant (un canal ReShade, un nom de DLL, exclu de Tout mettre à jour) s’affichent à côté.
- **Bouton d’installation** : **Installer**, **Réinstaller**, **Mettre à jour** (violet) ou **Installation...**.
- **Info** : bleu lorsqu’il y a des informations pour ce jeu. Un **◄** sur le bouton d’installation signifie qu’Info contient des notes utiles à lire d’abord.

### Ce qui nécessite quoi

- RenoDX, ReLimiter, Display Commander, DOF Fix et MFG Unlock nécessitent ReShade. Cliquez sur **Installer** sur l’un d’eux et RHI installe d’abord ReShade s’il n’est pas présent (et RE Framework avant ReShade sur les jeux RE Engine).
- Luma ajoute ReShade lui-même dans le cadre de son installation.
- ReLimiter et Display Commander ne peuvent pas être installés tous les deux dans un même jeu.
- Sur le canal **Sans extensions** de ReShade, RenoDX, ReLimiter et Display Commander ne sont pas disponibles.

## Anti-cheat et avertissements VAC

Les mods sont destinés aux jeux solo. RHI vous aide à éviter les problèmes de trois façons :

- **Jeux masqués** : les jeux dont l’éditeur interdit ReShade sont entièrement masqués de RHI, de sorte que ni RHI ni Optimiser ne proposent d’y installer quoi que ce soit (actuellement les jeux de Wargaming : World of Tanks, World of Tanks Blitz, World of Tanks: HEAT, World of Warships, World of Warships: Legends et World of Warplanes).
- **Liste anti-cheat** : les jeux figurant dans la liste anti-cheat de RHI reçoivent un avertissement avant l’installation, et certains outils (HSF, DXVK, les outils Expérimentaux) y sont bloqués.
- **Valve Anti-Cheat (VAC)** : RHI lit le cache local de Steam pour repérer les jeux Steam protégés par VAC. Avant d’y installer quoi que ce soit, il affiche un avertissement **Continuer / Annuler**, une fois par jeu. Cochez **Ne plus afficher** pour l’ignorer pour ce jeu.

## ReShade

RHI remplace l’installateur ReShade. Il télécharge ReShade avec support des extensions depuis reshade.me, et la compilation Nightly depuis les compilations GitHub de ReShade.

### Nom de fichier

RHI nomme la DLL ReShade selon l’API et la bitness du jeu :

| API du jeu | Fichier ReShade |
|---|---|
| DX10 / DX11 / DX12 | `dxgi.dll` |
| DX9 | `d3d9.dll` |
| DX8 | `d3d8.dll` |
| OpenGL | `opengl32.dll` |
| Vulkan | Couche Vulkan partagée de ReShade (voir [Jeux Vulkan](#jeux-vulkan)) |

- Certains jeux reçoivent un nom différent depuis le manifeste de RHI lorsque leur mod l’exige (par exemple `dinput8.dll` dans 007 First Light).
- Pour choisir le vôtre, utilisez ReShade ⚙ → **Configuration** → **Nom de la DLL ReShade**.
- Si OptiScaler ou Display Commander utilise déjà le nom de ReShade, RHI installe ReShade en tant que `ReShade64.dll` / `ReShade32.dll` afin qu’ils puissent le charger.
- Si le dossier du jeu contient déjà un fichier portant ce nom qui n’est pas ReShade (DXVK, Special K, ENB, un autre mod), RHI vous avertit et demande avant de le remplacer. Tout ce qu’il remplace est sauvegardé et remis en place à la désinstallation.

### ReShade ⚙

| Groupe | Paramètre | Fonction |
|---|---|---|
| **Configuration** | **API graphique** | Le même paramètre que dans Paramètres du jeu ⚙. |
| | **Canal ReShade** | Voir le tableau ci-dessous. |
| | **Nom de la DLL ReShade** | Le nom de fichier utilisé par ReShade dans ce jeu. Pas pour les jeux Vulkan. |
| | **Charger ReShade en tant qu’ASI** | Renomme ReShade en `ReShade64.asi` / `ReShade32.asi` afin qu’un chargeur ASI le charge. Le nom `.asi` s’affiche alors à côté de la version de ReShade. RHI n’installe pas de chargeur ASI pour vous ; ajoutez-en un depuis les [Extras](#partie-7--extras). Pas pour les jeux Vulkan. |
| **Shaders et extensions** | **Shaders** | Global, Personnalisé, Sélectionner, Global + Sélectionner ou Désactivé. Voir [Shaders par jeu](#shaders-par-jeu). |
| | **Extensions** | Global, Sélectionner, Global + Sélectionner ou Désactivé. Voir [Extensions par jeu](#extensions-par-jeu). |
| | **Sélectionner un préréglage ReShade** | Copie les fichiers de préréglage vers le jeu. Voir [Préréglages ReShade](#préréglages-reshade). |
| **Raccourcis** | **Touche de superposition**, **Touche de capture d’écran** | Les touches de ce jeu. Cliquez sur **Appliquer** après avoir défini chacune. |
| **Mises à jour** | **Tout mettre à jour** | Inclure ou Exclure le ReShade de ce jeu. |
| | **Garder ReShade.ini à jour** | **Non** signifie que RHI ne modifie jamais le `reshade.ini` de ce jeu, lors de l’installation, de la mise à jour ou d’un bouton « écrire dans tous les jeux ». |
| **Fichiers** | **Déployer ReShade.ini** | Fusionne le modèle de RHI dans le fichier ini du jeu, avec vos raccourcis, votre dossier de captures d’écran et votre luminosité maximale. Les paramètres présents uniquement dans l’ini du jeu sont conservés. |
| | **Sélectionner ReShade.ini** | Remplace l’ini du jeu par l’un des vôtres. Voir [Vos propres fichiers ReShade.ini](#vos-propres-fichiers-reshadeini). |
| | **Déployer ReShadePreset.ini** | Copie `%LOCALAPPDATA%\RHI\inis\ReShadePreset.ini` vers le jeu. |
| | **Ouvrir ReShade.ini**, **Ouvrir ReShade.log**, **Copier ReShade.log** | |

### Canal ReShade

| Canal | Fonction |
|---|---|
| **Stable** (par défaut) | La dernière version avec support des extensions. |
| **Nightly** | La dernière compilation de développement. Retéléchargée uniquement lorsqu’elle change. |
| **Async** | Compilations [ReShade Async de MohannedElfatih](https://github.com/MohannedElfatih/reshade/releases), téléchargées à la demande et dont les mises à jour sont vérifiées automatiquement à chaque nouvelle publication (fonctionne avec les jeux DirectX et Vulkan). |
| **Personnalisé** | Votre propre DLL ReShade. Placez-la dans `%LOCALAPPDATA%\RHI\Custom\ReShade\` et choisissez-la dans la boîte de dialogue. Si vous remplacez le fichier, RHI le redéploie lors de l’actualisation ou vérification de mise à jour suivante. |
| **Sans extensions** | ReShade standard sans support des extensions. Basculer dessus supprime ReShade avec extensions, RenoDX, ReLimiter et Display Commander. Les shaders continuent de fonctionner. |
| **Ancien...** | Choisir une version plus ancienne. Les jeux en mode Ancien sont exclus des mises à jour de ReShade. |
| **Ancien sans extensions...** | Choisir une version plus ancienne sans support des extensions. Comme Sans extensions, cela retire RenoDX, ReLimiter et Display Commander du jeu ; comme Ancien, le jeu est exclu des mises à jour de ReShade. Non proposé pour les jeux Vulkan. |

Les jeux dont l’anti-cheat bloque ReShade avec extensions passent automatiquement en **Sans extensions**, une seule fois (actuellement HELLDIVERS 2). Si vous rebasculez un tel jeu, votre choix est conservé.

### Paramètres pour tous les jeux

Dans **Paramètres → ReShade, RenoDX & Luma → Touches, captures d’écran et luminosité** :

- **Touche de superposition** (Home par défaut) et **Touche de capture d’écran** (Impr. écran).
- **Dossier de captures d’écran**, et **Dossier par jeu** pour attribuer à chaque jeu son propre sous-dossier.
- **Style de la liste d’effets** : Onglets ou Arborescence.
- **Extensions intégrées** : RHI désactive par défaut les extensions Generic Depth et Effect Runtime Sync propres à ReShade. **Activé** les laisse activées (les shaders basés sur la profondeur ont besoin de Generic Depth).
- **Position du menu ReShade** : **Gauche** ou **Droite** ancre le menu ReShade de ce côté de l’écran dans chaque jeu ; **Par défaut ReShade** laisse la disposition de chaque jeu intacte. Un jeu dans lequel vous avez détaché le menu ou l’avez disposé autrement conserve votre disposition.
- **Bannière de démarrage** : **Masquée** supprime le texte que ReShade affiche en haut de l’écran au lancement d’un jeu. Nécessite ReShade 6.9 ou ultérieur ; un petit indicateur de chargement peut encore apparaître pendant le chargement des effets.
- **Écrire ceci dans tous les jeux** applique ce qui précède partout maintenant.
- **Luminosité maximale** : le pic de luminosité de votre écran en nits (saisissez-le ou cliquez sur **Auto**). RHI l’écrit dans les préréglages de RenoDX lors de l’installation, de la mise à jour et du déploiement d’ini, et dans Luma lorsqu’il installe Luma. Le ⚙ choisit si cela se fait automatiquement et quels préréglages (1, 2, 3) le reçoivent. **Écrire la luminosité maximale dans tous les jeux** l’écrit partout maintenant, y compris dans chaque jeu où RHI a installé Luma (les jeux en cours d’exécution sont ignorés). Avec NR Nexus 2.2.0+, choisissez **Auto** et appliquez pour suivre l’écran réellement utilisé par le jeu, ou saisissez une valeur numérique pour la remplacer. Un Mode d’affichage explicite est prioritaire sur la valeur globale ; un pic **Custom** défini dans NR Nexus est toujours prioritaire. Les jeux Nexus en cours d’exécution sont ignorés.

Les boutons « écrire dans tous les jeux » ignorent les jeux masqués et les jeux dont **Garder ReShade.ini à jour** est réglé sur Non. Le modèle `reshade.ini` se trouve dans `%LOCALAPPDATA%\RHI\inis\` ; vous pouvez le modifier et RHI n’écrasera pas vos changements.

## RenoDX

Les mods [RenoDX](https://github.com/clshortfuse/renodx) remplacent le tonemapping d’un jeu pour offrir une véritable sortie HDR. Ils se chargent en tant qu’extensions ReShade.

### Comment un jeu obtient son mod

RHI fait correspondre chaque jeu par son nom dans sa base de données de mods RenoDX (la **Base de données RHI** ; vous pouvez passer au **Wiki RenoDX** dans Paramètres → Comptes & Données → **Source des données de mods**).

Lorsqu’un jeu n’a pas de mod dédié :

| Jeu | Solution de repli |
|---|---|
| Unreal Engine 4/5 | **UE Extended** (l’extension de Marat). Les jeux avec HDR natif reçoivent **UE Extended Native HDR**. |
| Unity | **Generic Unity** (l’extension de NotVoosh). RHI écrit également les paramètres par jeu depuis la base de données. |
| Moteur Source (jeux de la liste Source) | **Generic Source Engine**. Voir [Jeux sous moteur Source](#jeux-sous-moteur-source). |

- Certains mods sont hébergés hors de GitHub. Pour ceux-ci, le bouton affiche **Télécharger depuis Nexus Mods** (ou **Télécharger depuis Discord**) et ouvre la page. Après téléchargement, déposez le fichier sur RHI.
- **Avec une clé d’API Nexus Mods** (Paramètres → Comptes & Données → [Nexus Mods](#comptes--données)) : un compte Premium télécharge et installe le mod directement dans RHI. Un compte gratuit ouvre la page de téléchargement du fichier exact, de sorte que vous n’avez qu’à cliquer une fois sur Télécharger.
- Le ✓ ou 🔨 à côté du nom de l’extension installée indique si le mod est complet ou encore en cours de développement.
- **Mauvais mod, ou aucun ?** Ouvrez RenoDX ⚙ → **Correspondance de mod** et tapez le nom exact du mod dans **Nom du mod Wiki**. Pour empêcher toute correspondance pour un jeu, réglez **Recherche Wiki** sur **Ignorer le wiki**.

### RenoDX ⚙

Les lignes n’apparaissent que lorsqu’elles s’appliquent au jeu.

| Groupe | Paramètre | Fonction |
|---|---|---|
| (haut) | **UE-Extended** | Bascule entre UE-Extended et l’extension Unreal générique. |
| | **Nits max.** (avec **Auto**) | Luminosité maximale pour ce jeu uniquement, écrite dans chaque préréglage RenoDX de son `reshade.ini`. |
| | **Engine.ini HDR** | Écrit les paramètres HDR d’Engine.ini pour les jeux Unreal sans option HDR en jeu. Désactivez-le pour le SDR. |
| | **Mise à jour LUT à chaque image** | |
| | **Chemin de mise à niveau** | HDR / Désactivé ou SDR / Activé, pour les mods qui le proposent. |
| **Compatibilité** | Les paramètres de compatibilité du mod | Listes déroulantes pour les clés de compatibilité RenoDX dans le `reshade.ini` de ce jeu (proxy swapchain, encodage, format, etc.). Lancez le jeu une fois avec RenoDX installé pour les générer. |
| **Préréglages** | **Exporter les préréglages**, **Importer les préréglages** | Enregistre les préréglages RenoDX de ce jeu dans `RHI-RenoDX-Preset.txt` dans le dossier du jeu et les copie dans le presse-papiers, ou les restaure. |
| **RTX HDR**, **Auto HDR** | **Activer RTX HDR**, **Activer Auto HDR** | Voir [RTX HDR et Auto HDR](#rtx-hdr-et-auto-hdr). |
| **Correspondance de mod** | **Nom du mod Wiki**, **Recherche Wiki** | Voir ci-dessus. |
| **Mises à jour** | **Tout mettre à jour** | Inclure ou Exclure le RenoDX de ce jeu. |

### Configuration de UE-Extended

Lorsque UE-Extended est installé, RHI :

- ajoute les clés `[renodx]` dont il a besoin à `reshade.ini` (uniquement les clés manquantes ; les vôtres sont conservées) ;
- écrit les clés HDR dans l’`Engine.ini` du jeu et passe le fichier en lecture seule afin que le jeu ne l’écrase pas.

Désactiver UE-Extended supprime ces modifications.

### Jeux sous moteur Source

Le mod moteur Source de RenoDX s’installe en un clic pour les jeux de la liste Source (Half-Life 2, Portal, Portal 2, Left 4 Dead 2, Team Fortress 2, Garry’s Mod et d’autres). Ces jeux affichent un tag **Source Engine**.

1. Cliquez sur **Installer** sur la ligne RenoDX. Une boîte de dialogue explique d’abord la configuration.
2. RHI installe ReShade en tant que `d3d9.dll`, DXVK chargé via ReShade, ainsi que les paramètres `reshade.ini` et `dxvk.conf`, dans le bon dossier (`bin` pour les jeux 32 bits, le dossier principal pour les 64 bits ; Garry’s Mod reçoit les deux).
3. RHI ajoute `-insecure` aux arguments de lancement du jeu dans RHI. **Cela désactive VAC, ne rejoignez donc pas de serveurs sécurisés par VAC tant que le mod est installé.** Si vous lancez le jeu depuis Steam, ajoutez également `-insecure` à ses options de lancement là-bas.
4. Dans le jeu, réglez **High Dynamic Range** sur **Full** (Complet) dans les paramètres vidéo avancés.

La désinstallation supprime tout cela. Tant que le mod est installé, la ligne séparée [DXVK](#dxvk) n’est pas proposée, car le mod embarque le sien.

### Batman: Arkham City

Le mod RenoDX de boostedwarr, avec anti-aliasing DLAA et FSR, s’installe depuis la ligne RenoDX. RHI ajoute les fichiers DLSS et FSR nécessaires et règle les options du lanceur du jeu en conséquence (DirectX 11, MSAA et FXAA désactivés, Depth of Field activé). Une fenêtre contextuelle avant l’installation explique quoi faire en jeu. La désinstallation supprime tout ce que RHI a ajouté ; les options du lanceur restent telles quelles.

## RTX HDR et Auto HDR

Tous deux sont des alternatives à un mod RenoDX : activer l’un ou l’autre **désinstalle RenoDX** pour ce jeu. Un seul des deux peut être activé à la fois. Tous deux se trouvent dans RenoDX ⚙.

### RTX HDR

La conversion SDR vers HDR au niveau du pilote NVIDIA. Nécessite une carte NVIDIA RTX. La NVIDIA App n’est pas nécessaire : RHI active RTX HDR directement dans le pilote (les Driver Flags du profil). Écrire cela requiert les droits administrateur, Windows les demande donc sauf si le Mode Administrateur est activé.

1. Ouvrez RenoDX ⚙ et réglez **Activer RTX HDR** sur **Activé**. RHI écrit des valeurs de départ dans le profil NVIDIA du jeu, en utilisant votre luminosité maximale globale, et l’active dans le pilote (sans réduction de banding).
2. Le bouton d’installation devient **Configurer RTX HDR**. Cliquez dessus pour accéder aux paramètres :
   - **Luminosité maximale** : 400 à 2000 nits.
   - **Contraste** : −100 à +100, avec raccourcis Gamma 2.0 / 2.2 / 2.4.
   - **Gris moyen** : 10 à 100, ou **Auto**.
   - **Saturation** : −100 à +100.
   - **Réduction de banding** : aucune, faible ou élevée, plus les modes d’indicateur. Sans Mode Administrateur, Windows demande les droits administrateur lorsque cela change.
   - **Enregistrer par défaut** / **Définir par défaut** conservent et réutilisent vos valeurs préférées.

Désactiver RTX HDR supprime ses paramètres du profil.

### Auto HDR

L’Auto HDR de Windows 11, forcé sur ce jeu. Il fonctionne sur n’importe quelle carte graphique, même lorsque le paramètre Auto HDR global de Windows est désactivé.

1. Ouvrez RenoDX ⚙ et réglez **Activer Auto HDR** sur **Activé**.
2. Le bouton d’installation devient **Configurer Auto HDR**, avec un curseur **Luminosité** de 0 (aucun renforcement) à 100.

Les modifications prennent effet au lancement suivant du jeu.

## Luma Framework

Les mods [Luma](https://github.com/Filoppi/Luma-Framework) reconstruisent le rendu d’un jeu pour le HDR, souvent avec l’ajout du support DLSS.

**Quels jeux reçoivent Luma**

- **Mods nommés** provenant du wiki Luma, des publications GitHub et de Nexus Mods. Les mods disponibles uniquement sur Nexus affichent **Obtenir sur Nexus Mods** ; avec une [clé d’API Nexus Mods](#comptes--données), les comptes Premium les téléchargent et les installent dans RHI, et RHI compare les fichiers sur Nexus avec celui que vous avez, si bien qu’une modification de la page du mod n’apparaît pas comme une mise à jour. Les mods partagés sur Discord (tels que *Resident Evil 4 (2005)*) affichent **Obtenir sur Discord**, qui ouvre l’application Discord si elle est installée, ou votre navigateur sinon.
- Une entrée du wiki comportant une année dans son nom ne correspond qu’au jeu de cette année-là, donc *Resident Evil 4 (2005)* ne correspond pas à *Resident Evil 4 (2023)*.
- **Luma générique** pour tous les jeux Unreal Engine 4 (ils incluent tous un moteur de rendu DirectX 11) et les autres jeux Unreal Engine DX11, y compris Legacy Unreal. Les jeux UE5 ne le reçoivent que si vous réglez leur API graphique sur DirectX11. Les jeux marqués comme incompatibles sur le wiki Luma sont ignorés.

**Installation** : cliquez sur **Installer Luma**. ReShade n’a pas besoin d’être installé au préalable. RHI :

1. Extrait le mod dans le dossier du jeu. Si cela devait remplacer OptiScaler, DXVK, Special K ou ENB, il demande d’abord et conserve une sauvegarde.
2. Déploie sa version la plus récente de `nvngx_dlss.dll`, en sauvegardant celle du jeu.
3. Installe ou configure ReShade et `reshade.ini` pour Luma, avec votre luminosité maximale.
4. Installe dgVoodoo2 sur les jeux DX9 qui en ont besoin.
5. Pour Luma générique : applique les clés Engine.ini et les arguments de lancement issus du wiki Luma, ainsi que les paramètres TAA.

La version s’affiche comme **Compilation N**. Un mod Luma installé en déposant une archive ne peut pas être réinstallé automatiquement : déposez de nouveau l’archive sur la fenêtre.

**Luma ⚙** : **Tout mettre à jour** (Inclure ou Exclure). Les jeux Unreal Engine disposent aussi de **HDR au premier démarrage** (Par défaut / Désactivé / Activé) et **Paramètres TAA** (Désactivé / Activé).

**Compilations autonomes de Luma** : les compilations plus récentes de Luma jouent elles-mêmes le rôle du fichier `dxgi.dll` du jeu et chargent ReShade à côté d’elles. RHI les reconnaît automatiquement (depuis la ligne Luma ou une archive déposée), conserve le `dxgi.dll` propre au jeu en sauvegarde et place ReShade à côté en tant que `ReShade64.dll` (`ReShade32.dll` dans les jeux 32 bits). Dans ces jeux, OptiScaler, DXVK, Display Commander, les Extras et les DLL personnalisées ne prennent pas `dxgi.dll`. RenoDX peut ne pas fonctionner avec elles, car Luma gère le HDR lui-même : RHI laisse RenoDX installé mais passe sa ligne en ambre et explique pourquoi.

**Luma avec RenoDX** : RHI vous permet d’installer les deux dans le même jeu. La plupart des jeux n’ont besoin que d’un seul d’entre eux ; consultez **Info** du mod si vous n’êtes pas sûr.

**Dépôt Luma** : dans **Paramètres → ReShade & Luma**, vous pouvez basculer entre **Officiel (Filoppi)** (`Filoppi/Luma-Framework`) et **Izueh (expérimental)** (`Izueh/Luma-Framework`).

**Désinstaller** supprime les fichiers de Luma, restaure le `nvngx_dlss.dll` d’origine et retire l’argument de lancement et les clés Engine.ini qu’il a ajoutés. ReShade et vos propres shaders restent en place.

## RE Framework

Pour les jeux RE Engine (Resident Evil, Monster Hunter, Devil May Cry, Street Fighter 6 et d’autres), [RE Framework](https://github.com/praydog/REFramework-nightly) est installé en tant que `dinput8.dll` et doit être installé avant ReShade. RHI télécharge la compilation Nightly et la maintient à jour.

- Si un autre mod utilise déjà `dinput8.dll` dans le jeu, RHI vous le signale au lieu de l’écraser.
- Sur certains jeux avec OptiScaler installé, RHI bascule RE Framework vers la compilation PD-Upscaler.
- **⚙ → Fichiers → Supprimer le dossier _storage_** efface les données enregistrées de RE Framework pour le jeu.

## DOF Fix

Un correctif pour la profondeur de champ (depth of field) dans les jeux Unreal Engine 5.0 à 5.6. Il apparaît sous **Recommandé** pour les jeux UE 5.0 à 5.6 en 64 bits et tout jeu ajouté par le manifeste de RHI. Il nécessite ReShade et est inclus dans Tout mettre à jour. **Info** affiche ses notes de version.

Si le tag moteur d’un jeu indique simplement « Unreal Engine », cliquez sur le tag pour le marquer comme Unreal Engine 5 et rendre DOF Fix disponible.

## Limiteurs de frames

Deux limiteurs de frames sous forme d’extensions ReShade se trouvent sous **Limiteurs de frames — Choisissez-en un**. Tous deux :

- nécessitent ReShade avec support des extensions ;
- prennent en charge les jeux 32 bits et 64 bits ;
- sont maintenus à jour et inclus dans Tout mettre à jour ;
- désactivent la limite d’IPS du pilote NVIDIA pour ce jeu lorsqu’ils sont installés (la désinstallation restaure le paramètre global). Pour conserver la limite NVIDIA propre à chaque jeu à la place, réglez **Limite d’IPS du pilote à l’installation** sur **Ne pas toucher** dans Paramètres → Composants → ReLimiter.

Installer ReLimiter désactive également le **Mode faible latence** NVIDIA pour le jeu, car il entre en conflit avec le rythme d’images (frame pacing) de ReLimiter et peut provoquer des saccades.

### ReLimiter

[ReLimiter](https://github.com/RankFTW/ReLimiter) est un limiteur de rythme d’images avec un affichage à l’écran.

**v3 et v4**

- Sur une carte NVIDIA, chaque jeu reçoit **ReLimiter v4**. La v4 n’est testée que dans les jeux DirectX 12 en 64 bits, le ⚙ indique donc lorsqu’elle n’est pas testée dans un jeu ; choisissez la v3 là-bas si elle ne fonctionne pas bien.
- Les PC sans carte NVIDIA restent sur la dernière version v3.
- Lorsqu’un jeu passe entre v3 et v4, il reçoit un nouveau `relimiter.ini` issu de votre modèle, et l’ancien fichier est conservé en sauvegarde à côté.
- Installer la v4 vous avertit d’abord lorsque la Génération dynamique multi-images est activée dans les paramètres du pilote du jeu, et affiche un avis lorsqu’un mod de génération d’images des Extras est installé (leur fonctionnement simultané n’est pas garanti).

**ReLimiter ⚙**

| Groupe | Paramètre | Fonction |
|---|---|---|
| **Version** | **Version** | **Automatique** (recommandé), **v4 (dernière)**, **v3 (finale)** ou n’importe quelle version. Un jeu réglé sur une version choisie est exclu des mises à jour jusqu’à ce que vous choisissiez Automatique à nouveau. Vos paramètres sont conservés. |
| **Limiteur de frames** | **IPS cible** | **Auto VRR** (suit la plage VRR de votre écran), un plafond VRR pour un taux de rafraîchissement courant, ou **Personnalisé...** (20 à 1000). |
| **Compatibilité** | **Hooks DLSS** | Affiche les informations DLSS sur l’affichage à l’écran. Désactivez-le si un jeu plante. |
| **Mises à jour** | **Tout mettre à jour** | Inclure ou Exclure. |
| **Fichiers** | **Déployer relimiter.ini**, **Ouvrir relimiter.ini**, **Ouvrir le journal ReLimiter**, **Copier le journal ReLimiter** | |

**Paramètres pour tous les jeux** (Paramètres → Composants → ReLimiter) :

- **Touche de superposition** (F12 par défaut), plus les touches pour **Préréglage OSD précédent**, **Préréglage OSD suivant**, **Déplacer l’OSD**, **Assombrir les autres moniteurs** et **Soin OLED**.
- **IPS cible**, **Préréglages partagés** (tous les jeux partagent un seul fichier de préréglages d’affichage à l’écran) et **Hooks DLSS**.
- **Préférence de rythme (v4)** : Latence plus faible, Équilibré ou Plus fluide. Le même paramètre que dans la superposition propre à ReLimiter v4.
- **PC Latency (PCL)** : la v4 peut afficher la latence PC NVIDIA dans sa superposition. Cliquez sur **Autoriser PCL...**, acceptez l’invite administrateur, puis déconnectez-vous de Windows et reconnectez-vous. Cela ne se fait qu’une fois pour votre compte Windows.
- **Écrire dans tous les jeux ReLimiter** place ces paramètres dans chaque jeu disposant de ReLimiter maintenant.
- **Enregistrer dans le relimiter.ini global** les enregistre uniquement pour les nouvelles installations, laissant les jeux ayant déjà ReLimiter tels quels.

### Display Commander

[Display Commander](https://github.com/pmnoxx/display-commander) est un limiteur alternatif doté d’outils d’affichage. Il s’installe en tant que `zzz_display_commander.addon64` / `.addon32` avec `DisplayCommander.ini`.

**Display Commander ⚙** (modifiez ces paramètres jeu fermé) :

| Groupe | Paramètres |
|---|---|
| **Configuration** | **Nom de la DLL** |
| **Fréquence d’images** | **Limite d’IPS**, **Mode du limiteur d’IPS** (limiteur propre à Display Commander ou NVIDIA Reflex), **Injecter Reflex**, **Mode fenêtré** |
| **Reflex** | **Configuration auto de Reflex**, **Activer le mode veille Reflex**, **Utiliser les marqueurs Reflex**, **Générer les marqueurs Reflex** |
| **Autre** | **Délai de grâce Win+Haut** |
| **Mises à jour** | **Tout mettre à jour** |
| **Fichiers** | **Déployer DisplayCommander.ini**, **Ouvrir DisplayCommander.ini** |

---

# Partie 5 : Shaders, extensions et préréglages

## Packs de shaders

RHI gère 80 packs de shaders ReShade : chaque pack de l’installateur officiel de ReShade plus des packs populaires de la communauté. La plupart sont intégrés, et le manifeste distant de RHI en ajoute d’autres sans mise à jour de l’application. Chaque pack possède un lien **Détails** vers sa page de dépôt.

| Catégorie | Packs |
|---|---|
| **Essentiel** | Lilium HDR Shaders (nécessaire pour la plupart des outils HDR) |
| **Recommandé** | crosire reshade-shaders, PumboAutoHDR, MaxG2D Simple HDR Shaders, clshortfuse ReShade shaders, RenoFX HDR Toolkit, UltraShade, QD-OLED APL Fixer, SD Shaders |
| **Supplémentaire** | Tout le reste, dont iMMERSE, qUINT, METEOR, SweetFX, OtisFX, prod80, CorgiFX, ZenteonFX, Zenteon+, BaBa Shaders, CShade, CRT-Royale, VRToolkit, GShade-Shaders, LumaBoost, Glamarye Fast Effects, potatoFX, Shades by JakobPCoder, verfx, UniqFX, NiceGuy-Shaders, MLUT, ZN_FX, QuarkFX, Hybred-Shaders, Occult-Box, LXAA, RCAS, PSMAA, CRT-Standalone, Sony Megatron CRT, CRT-Dusha, Bandither, Authentic GBC, reshade-xhair, BurnInDim, Accessibility Shaders et plus encore |

### Choisir les shaders de chaque jeu

1. Décidez d’abord comment RHI gère les shaders, dans **Paramètres → ReShade, RenoDX & Luma → Shaders et extensions → Shaders** :
   - **Géré par RHI** : RHI déploie vos packs sélectionnés dans chaque jeu.
   - **Personnalisé** : RHI déploie uniquement vos propres shaders.
   - **Désactivé** : RHI ne déploie pas de shaders à moins qu’un jeu ait son propre réglage.
2. Cliquez sur **Shaders & Extensions → Shaders globaux** dans la barre supérieure.
3. Cochez les packs que vous souhaitez. Les packs sont des cartes avec leur description complète ; un pack sélectionné est mis en surbrillance, et la carte indique **Téléchargé** ou **Téléchargements au déploiement**.
4. Pour choisir des effets individuels, cliquez sur **Afficher N shaders** sur une carte et cochez des fichiers `.fx` individuels. Les packs dont dépend un shader sont sélectionnés automatiquement.
5. Cliquez sur **Déployer**. Seuls les fichiers nouveaux ou modifiés sont copiés dans vos jeux.

**Télécharger tous les shaders** (Paramètres, Activé par défaut) télécharge chaque pack au démarrage afin que les installations soient instantanées. Désactivez-le pour ne télécharger les packs qu’en cas de besoin.

### Profils de shaders

Le panneau **Profils** dans le sélecteur enregistre des sélections nommées :

- **Nouveau**, **Enregistrer**, renommer et supprimer.
- **Exporter** compresse le profil en zip et le copie dans le presse-papiers, prêt à être collé sur Discord. **Importer** en charge un.
- **Ouvrir le dossier personnalisé** ouvre votre propre dossier de shaders.

### Shaders par jeu

ReShade ⚙ → **Shaders et extensions** → **Shaders** :

| Mode | Effet |
|---|---|
| **Global** | Suit le réglage pour tous les jeux. |
| **Personnalisé** | Uniquement vos propres shaders. |
| **Sélectionner** | Ouvre le sélecteur pour ce jeu uniquement. Vous pouvez y charger un profil. |
| **Global + Sélectionner** | Les shaders globaux plus les packs que vous choisissez pour ce jeu. Les globaux sont grisés dans le sélecteur, et le jeu suit leurs modifications ultérieures. Si les shaders globaux sont sur Désactivé, seuls vos choix sont utilisés ; s’ils sont sur Personnalisé, vos propres shaders sont utilisés avec vos choix. |
| **Désactivé** | Aucun shader pour ce jeu. |

Les modes par jeu **Personnalisé**, **Sélectionner** et **Global + Sélectionner** fonctionnent toujours lorsque le paramètre global est sur Désactivé. Les shaders dont un composant a besoin (GITC Uplift, HSF, URTI, CRCGI, FrameWarp, DLSS5 Feeder) sont ajoutés en plus de votre choix et ne le modifient jamais.

### Vos propres shaders

Placez vos shaders dans `%LOCALAPPDATA%\RHI\reshade\Custom\Shaders\` et vos textures dans `%LOCALAPPDATA%\RHI\reshade\Custom\Textures\`. Les sous-dossiers sont conservés. Ils apparaissent sous **Shaders personnalisés** dans le sélecteur.

## Extensions ReShade

### Choisir les extensions pour chaque jeu

1. Cliquez sur **Shaders & Extensions → Extensions globales** dans la barre supérieure.
2. Cochez les extensions que vous souhaitez. La liste reprend la liste officielle d’extensions ReShade plus des extras ajoutés par RHI : RenoDX DevKit, DLSS Fix, ReShade HDR Metadata, RenoDX Upgrade, Depth3D Cursor Add-on, ReShade Screenshot Discord Fix et REST (ReshadeEffectShaderToggler). Chaque entrée renvoie vers sa page.
3. Cliquez sur **Déployer**.

Les extensions incompatibles entre elles sont bloquées avec un message vous indiquant laquelle désactiver en premier. Les outils gérés ailleurs par RHI (méthodes de Rendu Neural, MFG Unlock, BFI Presenter) ne figurent pas dans cette liste.

### Extensions par jeu

ReShade ⚙ → **Shaders et extensions** → **Extensions** : **Global**, **Sélectionner** (choisir des extensions pour ce jeu uniquement), **Global + Sélectionner** (les extensions globales plus celles que vous choisissez pour ce jeu) ou **Désactivé**. Avec **Global + Sélectionner**, les extensions globales sont grisées dans le sélecteur, et le jeu suit leurs modifications ultérieures. Non disponible sur le canal Sans extensions.

### Vos propres extensions

Placez les fichiers `.addon64` / `.addon32` dans `%LOCALAPPDATA%\RHI\Custom\Addons\`. Ils apparaissent sous **Extensions personnalisées** dans les deux sélecteurs.

### Où vont les extensions

Les extensions sont copiées dans le dossier du jeu, ou dans le dossier défini comme `AddonPath` dans le `reshade.ini` du jeu. RHI ne supprime que les fichiers qu’il a installés. Les extensions mises à jour sont actualisées dans vos jeux au démarrage.

## Préréglages ReShade

1. Placez vos fichiers de préréglage `.ini` dans `%LOCALAPPDATA%\RHI\inis\reshade-presets\`. Ou déposez simplement un préréglage sur la fenêtre RHI : RHI vérifie qu’il s’agit d’un préréglage ReShade, l’enregistre et demande quel jeu doit le recevoir.
2. Pour un seul jeu : ReShade ⚙ → **Shaders et extensions** → **Sélectionner un préréglage ReShade**. Cochez des préréglages et cliquez sur **Déployer**.
3. RHI propose ensuite d’installer les shaders et textures dont le préréglage a besoin.

Pour plusieurs jeux à la fois : Paramètres → Outils & Maintenance → **Déployer vers plusieurs jeux** → **Préréglage ReShade**.

## Vos propres fichiers ReShade.ini

1. Placez vos fichiers dans `%LOCALAPPDATA%\RHI\inis\reshade-inis\`. Ils peuvent porter n’importe quel nom, tel que `HDR TV.ini`.
2. ReShade ⚙ → **Fichiers** → **Sélectionner ReShade.ini**. Cochez-en un et cliquez sur **Déployer**.

RHI le copie dans le dossier du jeu sous le nom `ReShade.ini`, en remplaçant tout le fichier existant. L’ancien est conservé sous `ReShade.ini.rhi-backup`. Fermez d’abord le jeu, car ReShade enregistre ses paramètres à la fermeture du jeu.

L’installation ou la mise à jour de ReShade fusionne toujours le modèle propre à RHI dans l’ini du jeu. Pour conserver votre fichier exactement tel quel, réglez **Garder ReShade.ini à jour** sur **Non** dans le même ⚙.

---

# Partie 6 : DLSS et paramètres NVIDIA

## DLSS / Streamline

La section **DLSS / Streamline** gère les fichiers DLSS et Streamline d’un jeu ainsi que ses paramètres de pilote DLSS. Elle affiche son contenu dès que RHI a trouvé des fichiers DLSS ou Streamline dans le jeu.

RHI scanne le dossier du jeu en arrière-plan et mémorise le résultat. Si vous avez ajouté DLSS à un jeu ou si la section est manquante, sélectionnez le jeu et cliquez sur le bouton Actualiser, ce qui le rescanne entièrement. Si cela ne suffit toujours pas, [actualisez complètement ce jeu](#actualiser-complètement-un-jeu).

### Colonnes

| Colonne | Fichier | Contrôles |
|---|---|---|
| **DLSS Super Resolution** | `nvngx_dlss.dll` | Version, Préréglage, Échelle de rendu |
| **Ray Reconstruction** | `nvngx_dlssd.dll` | Version, Préréglage, Échelle de rendu |
| **Génération d’images** | `nvngx_dlssg.dll` | Version, Préréglage, **Multi Frame Gen** |
| **Rendu Neural** | `nvngx_dlssnr.dll` | Version, Préréglage |
| **Streamline** | `sl.*.dll` | Version, **Application rapide**, **Restaurer DLSS/SL** |

Un composant dont le jeu ne dispose pas affiche **Aucun**.

### Changer une version de DLSS

1. Ouvrez la liste déroulante **Version** dans la colonne voulue.
2. Choisissez parmi :
   - **Par défaut (x.x.x)** : la version fournie avec le jeu. La choisir restaure le fichier d’origine.
   - N’importe quelle version listée, la plus récente en premier. Elle est téléchargée lorsque vous la sélectionnez.
   - **Personnalisé** : votre propre DLL depuis `%LOCALAPPDATA%\RHI\Custom\DLSS\` (ou `Custom\Streamline\`).
   - **Remplacement NVIDIA** (Super Resolution, Ray Reconstruction, Génération d’images) : demande au pilote de charger sa propre DLL la plus récente. C’est l’équivalent du remplacement DLSS dans la NVIDIA App.

Bon à savoir :

- La première fois que RHI remplace un fichier, il conserve l’original. Les originaux Streamline sont compressés en zip dans `%LOCALAPPDATA%\RHI\StreamlineBackups\` ; si cette sauvegarde ne peut pas être créée, le remplacement est refusé.
- Streamline est échangé comme un ensemble : seuls les fichiers `sl.*.dll` que le jeu possède déjà sont remplacés.
- DLSS 1.x Super Resolution et Streamline ne peuvent pas être échangés (ils sont incompatibles avec les versions plus récentes).
- Les fichiers installés ou encore utilisés par un autre composant RHI (OptiScaler, RTX Encore, une méthode de Rendu Neural) ne sont pas touchés par Par défaut et Restaurer.
- Si RHI ne peut pas écrire dans le dossier (le jeu est en cours d’exécution, ou l’accès est refusé), il affiche **Impossible de changer les fichiers DLSS** et remet tout comme avant.

### Préréglages

Écrits dans le profil pilote NVIDIA du jeu. Ils fonctionnent sans autre outil et ne nécessitent pas les droits administrateur.

| Composant | Options |
|---|---|
| Super Resolution | Par défaut, E et F (CNN), J et K (transformateur de première génération, DLSS 4), L et M (transformateur de deuxième génération, DLSS 4.5), Recommandé par NVIDIA |
| Ray Reconstruction | Par défaut, D et E (transformateur de première génération), F (transformateur de deuxième génération), Recommandé par NVIDIA |
| Génération d’images | Par défaut, A, B, C, Recommandé par NVIDIA |
| Rendu Neural | Par défaut, A, B, Recommandé par NVIDIA |

**Par défaut** supprime le remplacement, afin que le jeu utilise la valeur par défaut du pilote. De nouveaux préréglages peuvent arriver via le manifeste distant de RHI sans mise à jour de l’application.

### Échelle de rendu

Super Resolution et Ray Reconstruction : **Désactivée** (le jeu décide), 100 % DLAA, 99 % DLAA Alt, 88 % DLAA Lite, 77 % Ultra Quality, 75 % Quality+, 67 % Quality, 58 % Balanced, 50 % Performance, 45 % Performance−, 33 % Ultra Perf, ou **Personnalisée** (saisissez 33 à 100 et appuyez sur Entrée).

### Application rapide et Restaurer

- **Application rapide** applique vos défauts DLSS à ce jeu en un clic. Définissez-les d’abord dans Paramètres → DLSS / Streamline → **Configurer les défauts**. Elle ignore les composants que le jeu ne possède pas.
- **Restaurer DLSS/SL** remet en place chaque DLL d’origine, réinitialise les préréglages et échelles de rendu sur Par défaut, efface les paramètres de Génération multi-images et désactive le Remplacement NVIDIA.

### Profils NVIDIA

RHI trouve le profil pilote NVIDIA du jeu par son nom, puis par ses exécutables. Lorsque NVIDIA possède deux profils aux noms presque identiques, RHI demande au pilote lequel le jeu utilise. S’il n’y a aucun profil, RHI en crée un la première fois que vous modifiez un paramètre.

## Rendu Neural (DLSS 5)

La section **Rendu Neural** installe les outils de rendu neural DLSS 5. Installer n’importe quelle méthode installe également ReShade s’il n’est pas présent.

### Installer une méthode

1. Ouvrez la section **Rendu Neural** du jeu. RHI a déjà sélectionné GITC Uplift ; les méthodes qui ne peuvent pas fonctionner dans le jeu sont grisées. Dans Tabs et Spotlight, les méthodes s’affichent sous forme de cartes, et celle installée porte un badge **Installé**.
2. Changez **Méthode** si vous en souhaitez une autre.
3. Réglez les options souhaitées (versions, NR Cost Scaler, Foveated ; dans Tabs et Spotlight, elles se trouvent dans la carte **Extensions et options**).
4. Cliquez sur **Installer le Rendu Neural** (ou **Installer l’extension Feeder**).

**✕** retire la méthode. Changer de méthode retire d’abord l’ancienne.

### Méthodes

| Méthode | Pour | Ce qu’elle installe |
|---|---|---|
| **[GITC Uplift](https://github.com/ghostinthecamera/GITC-Uplift)** | Presque n’importe quel jeu sur carte RTX, avec ou sans DLSS : DX9 à DX12, Vulkan et OpenGL, 64 bits et 32 bits | L’extension Uplift, son utilitaire 64 bits, la DLL NR (dans son propre dossier `GITC-Uplift`) et ses shaders |
| **[NR Nexus](https://github.com/williamstosh/DLSS5-NR-Nexus)** | Jeux RTX pris en charge avec ou sans DLSS natif : DirectX 11/12 et Vulkan 64 bits, ainsi que les jeux 32 bits et les API plus anciennes via [Bridge et des convertisseurs compatibles](#utiliser-nr-nexus) (RHI 2.9.7.7+) | L’extension NR Nexus et ses fichiers d’accompagnement (bibliothèque d’exécution NR RTX 20-50, DLSS SR/DLAA sur les chemins natifs, détectés et de présentation applicables, NR fovéé, et génération multi-images : NVIDIA VFG, XeSS-FG, DLSS-G, FSR FG et Frayxel-FG). Les installations avec Bridge incluent le Carrier 64 bits. |
| **ShortFuse DLSS Tool** | La plupart des jeux avec DLSS natif (DX9, DX11, DX12, Vulkan ; 64 bits) | L’extension DLSS de ShortFuse ainsi que l’ensemble complet DLSS et Streamline |
| **DLSS5 Tool** | Jeux DX12 avec DLSS natif (64 bits) | L’extension DLSS5 Tool ; met à niveau DLSS vers la version la plus récente et ajoute la DLL NR |
| **DLSS5 Feeder** | Jeux sans DLSS, y compris OpenGL, DX9 et jeux 32 bits | L’extension Feeder (et son hôte 64 bits pour les jeux 32 bits), DLSS5 Tool, les DLL NR et DLSS et le shader de Feeder. Feeder est ajouté au préréglage ReShade du jeu aux côtés de vos autres effets. Les jeux DX9 reçoivent aussi dgVoodoo2 |

**Celle que RHI choisit** : GITC Uplift, dans tous les jeux où elle peut tourner (elle est en premier dans la liste **Méthode**). Un jeu où vous avez déjà choisi ou installé une méthode la conserve, et les préréglages Optimiser réglés sur la méthode automatique installent Uplift.

**DLSS5 Tool + DX11 Bridge** n’est plus proposé : GITC Uplift fait la même chose dans les jeux DX11 et Vulkan avec DLSS, en une seule installation. Les jeux qui ont déjà le Bridge l’affichent toujours, afin que vous puissiez le retirer ou changer de méthode ; le retirer supprime aussi DLSS5 Tool et remet en place les fichiers DLSS du jeu.

### Utiliser GITC Uplift

1. Installez-le, puis démarrez le jeu.
2. Ouvrez ReShade (Home) et allez dans l’onglet **GITC Uplift**.
3. Activez le Rendu Neural. **À partir d’Uplift 2.0, il démarre désactivé à chaque lancement du jeu.** Vous pouvez définir une touche marche/arrêt à la place : Paramètres → Composants → **GITC Uplift** → **Touche marche/arrêt NR**, puis **Écrire la touche dans tous les jeux Uplift**.
4. Choisissez un **Look**, utilisez **Keep faces** pour préserver les visages des personnages fidèles à l’original, et baissez **Resolution** pour gagner en vitesse.

Dans les jeux sans DLSS, Uplift obtient ses vecteurs de mouvement depuis iMMERSE LaunchPad, que RHI installe et active. Dans les jeux avec DLSS, il utilise ceux du jeu ; activez le bouton **iMMERSE LaunchPad** dans la section Rendu Neural si ceux-ci semblent incorrects.

### Utiliser NR Nexus

NR Nexus se télécharge à la demande (~470 Mo) la première fois que vous l’installez, suit tous les fichiers d’accompagnement pour une suppression propre, prend en charge l’épinglage de version et se met à jour tout seul lorsqu’il est réglé sur **Dernière**.

- Cliquez sur le bouton **⚙** à côté de **Installer** pour préconfigurer les paramètres de Génération d’images de NR Nexus dans `reshade.ini` avant le lancement (pratique, car changer de mode de gén. d’images nécessite un redémarrage du jeu) : l’algorithme, la sortie et le multiplicateur, y compris **Dynamique** avec la sortie NVIDIA Streamline dans NR Nexus 2.0 et ultérieur, ainsi que **Luminosité maximale (NR Nexus)** (**Auto** pour suivre l’écran du jeu, le pic global ou la valeur imposée par les Modes d’affichage ; une valeur manuelle définie dans NR Nexus est prioritaire).
- Pour choisir à quel endroit le NR s’exécute parmi vos effets ReShade, faites glisser **NR Nexus (Drag to Set NR Position)** à cet endroit dans la liste de ReShade et cochez-le. RHI l’ajoute aux shaders du jeu avec NR Nexus 1.9 et ultérieur, sauf si le jeu possède son propre dossier `reshade-shaders`.
- Également disponible dans les préréglages Optimiser, `RHI.Cli` et MCP sous le nom `nr-nexus`.
- L’engrenage de NR Nexus 3.0.0 utilise les paramètres de la version installée : plein écran Auto, entrée de gén. d’images Auto, gén. d’images Activée/Désactivée et Scene Feed. Frayxel-FG (2.2+) utilise NVIDIA Streamline et dispose de sa propre qualité et de sa propre protection du HUD. Les paramètres déjà enregistrés sont conservés. En jeu, **Ctrl+F12** ou **Menu+View** sur la manette ouvre/ferme la fenêtre flottante de Nexus ; **Home → Add-ons → NR Nexus** ouvre le panneau intégré à ReShade.

**Bridge (RHI 2.9.7.7 ou plus récent).** Pour les jeux 32 bits et les anciennes API graphiques pris en charge, sélectionnez le véritable EXE du jeu et installez NR Nexus depuis la section Rendu Neural. RHI associe le paquet Bridge à la version sélectionnée, propose le convertisseur compatible requis dans le même processus d’installation et réutilise les composants compatibles déjà installés. RHI installe l’extension qui correspond au jeu et place le programme de traitement 64 bits et ses fichiers dans `NR-Nexus-Carrier`.

- Vérifiez **Jeu** et **Carrier** séparément dans l’état de ReShade. Avec des paquets compatibles, **Officiel existant** signifie que RHI a vérifié la DLL ReShade 6.9.1 complète (avec support des extensions) du jeu et la laissera en place lors du retrait. **Officiel** utilise une copie officielle vérifiée. **Intégré** utilise la copie du paquet sélectionné. RHI conserve les dossiers d’extensions propres au jeu et s’arrête si un autre proxy utilise déjà le paramètre requis.
- Dans les jeux **Source** à plusieurs moteurs de rendu, réglez **API graphique** pour correspondre au moteur de rendu avec lequel vous jouez. Par exemple, sélectionnez DirectX 9 pour le lancement DirectX 9 normal, ou sélectionnez Vulkan et ajoutez `-vulkan` si le jeu inclut ce moteur de rendu. Laissez en place les modules graphiques propres au jeu.
- Pour Vulkan ou DXVK avec Bridge, sélectionnez l’EXE du jeu comme **Exécutable de lancement**. RHI transmet sans les modifier les arguments du mode d’affichage actif ou les arguments de lancement du jeu. Démarrez le jeu directement depuis RHI sans privilèges administrateur. RHI configure la couche ReShade locale pour ce jeu uniquement, ainsi que la couche WSI Vulkan si le paquet l’inclut. Les lanceurs des boutiques peuvent perdre ces paramètres.
- Ouvrez **⚙ → Affichage → Mode plein écran** pour conserver **Suivre le jeu** ou choisir **Forcer le plein écran sans bordures**. NR Nexus 3.0.0 propose également **Auto**, qui convertit le plein écran exclusif détecté lorsque cela est pris en charge et laisse les fenêtres ordinaires inchangées. Réglez la résolution et le taux de rafraîchissement séparément.
- Retirez Bridge avant de changer de convertisseur ou de réinstaller ReShade.

### Utiliser DLSS5 Feeder

Appuyez sur **Alt+C** dans le jeu pour ouvrir le menu de Feeder. Les nouvelles installations utilisent les vecteurs de mouvement intégrés à Feeder ; un jeu qui utilisait déjà LumeniteFX le conserve.

### DLSS 5 Neural Sliders

[DLSS 5 Neural Sliders](https://github.com/speedlemur/dlss5-neural-sliders) par speedlemur (`renodx-dlss5sliders.addon64`) ajoute six curseurs DLSS 5 en direct et des préréglages rapides à la superposition de ReShade, sans coût GPU supplémentaire.

1. Installez une méthode de Rendu Neural 64 bits (GITC Uplift, NR Nexus, ShortFuse DLSS Tool, DLSS5 Tool ou DLSS5 Feeder).
2. Activez **Neural Sliders** dans la section Rendu Neural (la carte **Extensions et options** dans Tabs et Spotlight).

RHI le maintient à jour, et le retire lorsque vous le désactivez ou retirez la méthode.

### Versions

- **Version Uplift**, **Version NR Nexus**, **Version SF**, **Version DLSS5 Tool** et **Version Feeder** (selon le cas) : **Dernière** (maintenue à jour) ou une version épinglée.
- **Version DLL NR** : Dernière ou une compilation spécifique de `nvngx_dlssnr.dll`. La liste contient la 310.9.16 d’origine de NVIDIA et la compilation modifiée « 310.9.16 (20/30/40/50) », qui est celle par défaut.

- **Version DLL SR** (NR Nexus uniquement) : **Intégrée** (par défaut) utilise la DLL SR privée de la version de NR Nexus choisie ; **Dernière** suit les versions stables de SR les plus récentes ; choisissez une version précise pour l’épingler jeu par jeu. La changer alors qu’elle est installée remplace uniquement `NR-Nexus/nvngx_dlss.dll`. Revenir à **Intégrée** restaure la DLL de la version de NR Nexus actuellement installée. Le DLSS propre au jeu reste inchangé. Pour une installation manuelle ou une version plus ancienne sans DLL SR gérée, installez d’abord NR Nexus avec SR via RHI.

Changer une version de DLL alors qu’elle est installée ne remplace que ce fichier.

### Options

- **NR Cost Scaler** (Désactivé par défaut) : installe également un proxy qui exécute le modèle neural à coût réduit (75 % par défaut). Réglez-le avant l’installation ; il est verrouillé tant qu’une méthode est installée. ShortFuse DLSS Tool intègre déjà cela, et ce n’est pas proposé avec GITC Uplift.
- **Ordre de chargement ZZZ** (ShortFuse uniquement) : renomme l’extension pour qu’elle se charge en dernier.
- **Foveated** (DLSS5 Tool, Désactivé par défaut) : installe [FoveatedDLSS5](https://github.com/maximedgoulet/FoveatedDLSS5) à la place de l’extension standard. Le Rendu Neural tourne à pleine résolution au centre de l’écran, à résolution réduite autour, et pas du tout sur les bords. L’auteur a mesuré environ 65 % d’IPS en plus, surtout sur les écrans ultrawide. C’est une préversion compilée sur une version plus ancienne de DLSS5 Tool. Activez la fovéation et définissez les zones dans les paramètres de l’extension dans la superposition de ReShade.
- **ShortFuse ⚙ → Configurer automatiquement ReShade pour Gén. d’images** (Désactivé par défaut) : configure ReShade pour se charger via ASI Loader avec les hooks Streamline. Inutile sur ShortFuse v0.54 ou ultérieur.

RHI suit les fichiers partagés tels que `nvngx_dlssnr.dll`, de sorte que retirer un outil ne supprime pas un fichier qu’un autre outil utilise encore.

## Paramètres du pilote

La section **Paramètres du pilote** modifie le profil NVIDIA de ce jeu. Les changements s’appliquent dès que vous les sélectionnez. **Elle nécessite le [Mode Administrateur](#windows-et-mode-administrateur)** : sans lui, la section est grisée et l’indique.

| Groupe | Paramètres |
|---|---|
| **VSync et latence** | **Mode** (la valeur globale, Contrôlé par l’application, Forcer désactivé, Forcer activé, Fast Sync), **Contrôle du déchirement** (Standard / Adaptatif), **Faible latence** (Désactivé / Activé / Ultra) |
| **ReBAR** | **Activer** (Auto / Désactivé / Activé), **Mode** (Standard / Optimisé), **Limite de taille** (512 Mo à 4 Go). Mode et taille nécessitent Activer = Activé |
| **Smooth Motion** (RTX 40 et plus récentes) | **Activer**, **API autorisées**, **Flip Pacing**. L’activer règle API autorisées sur Toutes et verrouille Faible latence sur Ultra ; le désactiver restaure votre valeur précédente de Faible latence |
| **Alimentation, G-Sync et IPS** | **Mode d’alimentation**, **G-Sync** (Activé / Désactivé), **Limite d’IPS** (la limite globale, Désactivée, un plafond VRR ou Personnalisée) |
| **Filtrage de texture** | **Biais LOD**, **Filtrage anisotrope** (Contrôlé par l’application, 2x à 16x), **Qualité** (Par défaut, Haute qualité, Qualité, Performance, Haute performance) |

- **Biais LOD** : un biais négatif rend plus nettes les textures floues laissées par le DLSS de certains jeux. La liste indique une valeur de départ pour chaque mode DLSS (par exemple −0,625 pour DLSS Quality). RHI active également le paramètre du pilote dont les jeux DirectX 10, 11 et 12 ont besoin pour que le biais fonctionne.
- **Restaurer les défauts** réinitialise tout le profil NVIDIA de ce jeu (préréglages, échelle de rendu, MFG, remplacements et paramètres du pilote) et restaure ses fichiers DLSS/Streamline d’origine. Une confirmation est demandée et l’action est irréversible.

Les défauts pour tous les jeux se trouvent dans [Paramètres → Paramètres du pilote](#paramètres-du-pilote-pour-tous-les-jeux).

## Mises à jour du pilote NVIDIA

Sur les cartes NVIDIA, RHI recherche les nouveaux pilotes, **Game Ready** ou **Studio** (selon votre choix), et vous prévient lorsqu’un nouveau sort, avec un lien vers les notes de version de NVIDIA. Cliquez sur **OK** pour fermer l’avis, ou sur **Télécharger et installer**. Le même bouton se trouve dans la section Paramètres du pilote de chaque jeu et dans Paramètres → Paramètres du pilote → **Mises à jour du pilote**, qui contient aussi **Vérifier maintenant** et les options.

**Ce qui est installé**

| Choix | Fonction |
|---|---|
| **Pilote uniquement** (par défaut) | Uniquement le pilote d’affichage, sans la NVIDIA App, la télémétrie ni les autres suppléments (comme NVCleanstall). |
| **Choisir les composants...** | Cochez ce que vous voulez : HD Audio (son via HDMI / DisplayPort), PhysX, la NVIDIA App et plus. La NVIDIA App embarque la télémétrie de NVIDIA avec elle. |
| **Installateur NVIDIA complet** | L’installation habituelle de NVIDIA. |

**Installation propre** est une case à cocher. Les ordinateurs portables conservent toujours leurs composants de gestion d’énergie.

**Comment cela fonctionne**

1. RHI propose de sauvegarder les paramètres de vos profils du pilote.
2. Il télécharge le pilote depuis NVIDIA, vérifie qu’il est signé par NVIDIA, et lance l’installateur propre à NVIDIA.
3. RHI se ferme pendant le remplacement du pilote et se rouvre une fois l’installateur NVIDIA fermé.
4. Une fois le nouveau pilote actif, RHI propose de restaurer les paramètres de vos profils (la dernière sauvegarde, s’il n’y avait rien à sauvegarder parce que la carte n’avait aucun pilote fonctionnel).

RHI ne démarre pas la mise à jour tant qu’un autre installateur NVIDIA est ouvert, et propose toujours le pilote lorsque la carte n’a aucun pilote fonctionnel (par exemple après un échec d’installation).

## Génération multi-images (RTX série 50)

1. Dans la section DLSS / Streamline du jeu, cliquez sur **Multi Frame Gen** en bas de la colonne Génération d’images. (Le jeu doit avoir une DLL DLSS Génération d’images.)
2. Un avis explique que MFG nécessite une carte RTX série 50, avec le pilote 572.16 ou ultérieur pour le mode Fixe et 595.97 ou ultérieur pour le mode Dynamique. Cochez **Ne plus afficher cet avertissement** pour l’ignorer la prochaine fois.
3. Réglez **Mode Gén. d’images** : Par défaut, **Fixe** ou **Dynamique**.
4. Réglez **Nombre d’images** : 2x à 6x (Fixe), ou jusqu’à 2x à 6x (Dynamique).
5. Pour Dynamique, réglez **IPS cible** : Désactivé, Taux de rafraîchissement max., un plafond VRR ou Personnalisé (20 à 1000).

Les changements s’appliquent à mesure que vous les effectuez. Les défauts pour la Génération dynamique multi-images se trouvent dans Paramètres → DLSS / Streamline → **Génération multi-images (RTX 50)**.

Pour les cartes RTX séries 20, 30 et 40, voir les [outils de génération d’images](#outils-de-génération-dimages) dans Extras.

---

# Partie 7 : Extras

## Contenu des Extras

| Groupe | Outils |
|---|---|
| (haut) | **ASI Loader**, **OptiScaler**, **Unity Bridge** (jeux Unity) |
| **Gén. d’images pour tout jeu** | **HSF**, **RTX Encore** |
| **Jeux avec DLSS Gén. d’images** | **ANR (Standalone)**, **DLSS Enabler**, **Universal MFG Unlocker**, **MFG Unlock**, **DLSSG for SM86** |
| **Netteté du mouvement** | **BFI Presenter** |
| **HDR sur écrans SDR** | **HDR Bridge** |
| **Mises à niveau d’API** | **DXVK**, **dgVoodoo2** |
| | **DLL personnalisées** : vos propres DLL. Voir [DLL personnalisées](#dll-personnalisées) |

Survolez le nom d’une ligne pour voir ce qu’elle fait et quelles cartes graphiques, jeux et API elle prend en charge. Lorsque quelque chose ne peut pas être installé, son bouton indique pourquoi.

**Masquez ce que vous n’utilisez pas.** Faites un clic droit sur un composant et choisissez **Masquer ce composant**, ou activez cette option dans son ⚙. Il est alors retiré des Extras pour chaque jeu, sauf là où il est installé. **Afficher masqués**, en haut des Extras, liste ceux qui sont masqués avec un bouton **Réafficher**. Le masquage ne change que la liste : les mises à jour et les préréglages Optimiser fonctionnent comme avant.

**Noms de fichiers.** Plusieurs de ces outils se chargent en prenant le nom d’une DLL système. Lorsque vous en installez un, RHI demande quel nom utiliser. Les noms déjà utilisés par ReShade, OptiScaler, Display Commander, ASI Loader ou un autre extra sont grisés, avec l’outil qui les utilise. Si le jeu possède déjà un fichier portant ce nom, RHI le sauvegarde et le restaure à la désinstallation.

Dans **Cyberpunk 2077**, `version.dll` et `winmm.dll` sont toujours gardés libres (Cyber Engine Tweaks et RED4ext les utilisent, même lorsque Mod Organizer 2 les garde hors du dossier du jeu).

**Fonctionner aux côtés d’ASI Loader.** Lorsque ASI Loader est installé, les listes de noms proposent également une version **Hooked** de son nom (par exemple `versionHooked.dll` lorsque ASI Loader est `version.dll`). ASI Loader charge ce fichier, de sorte que les deux fonctionnent ensemble.

**Les outils incompatibles entre eux** ne peuvent pas être installés dans le même jeu. Le bouton d’installation affiche **Retirer X d’abord** :

- OptiScaler avec DLSS Enabler ou RTX Encore.
- Un seul parmi DLSS Enabler, Universal MFG Unlocker, MFG Unlock et DLSSG for SM86.
- RTX Encore avec n’importe lequel de ces quatre-là.
- HSF avec DLSS Enabler ou DLSSG for SM86.

**Avertissements avant l’installation**

- **Anti-cheat** : Universal MFG Unlocker, MFG Unlock et DLSSG for SM86 avertissent d’abord dans un jeu figurant sur la liste anti-cheat de RHI. HSF et DXVK sont bloqués dans ces jeux.
- **Code source fermé** : RTX Encore, DLSSG for SM86 et ANR vous informent d’abord que leurs auteurs ne publient que la DLL, pas le code source. Vous décidez de poursuivre ou non.

**ANR (Standalone)** installe le module unifié à déposer (`_nvngx.dll` + `anr\`) d’[Apex Neural Rendering (ANR 0.2.0)](https://github.com/apex-compute/ANR) directement dans les jeux DirectX 12 et Vulkan 64 bits avec DLSS, sans qu’OptiScaler soit nécessaire (également disponible dans les préréglages Optimiser). Utilisez son ⚙ pour configurer Super Resolution, Ray Reconstruction, la Génération d’images, le HUD d’état (`F11`), le multiplicateur d’images maximal, l’entrée du HUD et la solution de repli ; la désinstallation restaure proprement toute sauvegarde `.original`.

**ASI Loader** ([Ultimate ASI Loader](https://github.com/ThirteenAG/Ultimate-ASI-Loader)) charge les modules `.asi`. Cliquez sur **Installer ASI Loader** et choisissez un nom ; les noms recommandés sont marqués. Si le nom choisi existe déjà dans le jeu, le fichier existant est conservé sous le nom `<nom>Hooked.dll` et reste chargé.

## OptiScaler

[OptiScaler](https://github.com/optiscaler/OptiScaler) permet aux entrées DLSS, FSR ou XeSS d’un jeu de piloter un autre moteur de mise à l'échelle (FSR 3/4, XeSS, DLSS), et peut ajouter ou remplacer la génération d’images. Uniquement pour les jeux 64 bits.

### Avant votre première installation

Réglez ceci une fois dans **Paramètres → Composants → OptiScaler** :

- **Type de GPU** : NVIDIA, AMD ou Intel.
- **Entrées DLSS** (AMD et Intel) : indique si les entrées DLSS du jeu doivent être utilisées.
- **Touche de superposition** pour le menu d’OptiScaler (Inser par défaut).
- **Version par défaut** : utilisée lorsque vous installez OptiScaler dans un jeu pour lequel vous n’avez pas choisi de version.

Le type de GPU et les entrées DLSS déterminent quel modèle d’ini reçoivent les nouvelles installations.

### Installer OptiScaler dans un jeu

1. Cliquez sur **⚙** sur la ligne OptiScaler et choisissez **Version d’OptiScaler** (voir le tableau ci-dessous). Passez cette étape pour utiliser votre version par défaut.
2. Définissez éventuellement le **Nom de la DLL** dans le ⚙ (`dxgi.dll` par défaut, `winmm.dll` dans les jeux Vulkan).
3. Cliquez sur **Installer**. RHI :
   - copie OptiScaler dans le jeu, en sauvegardant tout fichier qu’il remplace ;
   - écrit `OptiScaler.ini` depuis votre modèle, avec le chargement de ReShade et des modules ASI activé et votre touche de superposition ;
   - copie les DLL DLSS, Ray Reconstruction et Génération d’images les plus récentes de RHI dans le jeu (originaux sauvegardés) ;
   - installe **OptiPatcher**, qui est maintenu à jour.
4. Ouvrez à nouveau le ⚙ pour régler la mise à l'échelle et la génération d’images, ou choisir un préréglage.

Le ⚙ d’OptiScaler dispose aussi des boutons **Installer** (**Réinstaller** lorsqu’il est installé) et **Désinstaller** en haut, à côté de **Vérifier maintenant**, afin que vous puissiez choisir une version et l’installer sans quitter le ⚙. Il se rouvre une fois terminé.

Si ReShade utilise le même nom de fichier, RHI renomme ReShade en `ReShade64.dll` et OptiScaler le charge. Désinstaller OptiScaler redonne à ReShade son nom normal.

### Versions

| Version | Ce que c’est |
|---|---|
| **Stable** | La version officielle. |
| **Nightly** | La compilation quotidienne. **Compilation Nightly** choisit « Dernière (mise à jour auto) » ou épingle une compilation récente. |
| **DLSS NR** | Fork communautaire avec Rendu Neural DLSS. Installe aussi `nvngx_dlssnr.dll`. |
| **F5 DLSSNR** | Fork multi-passes de Rendu Neural par janblade. |
| **Feeder NR**, **NR PreSR MFG**, **OpenNR**, **Venom** | Forks communautaires. RHI les maintient à jour comme les autres ; d’autres peuvent arriver via le manifeste distant. |
| **Compilations personnalisées** | Compilations que vous ajoutez vous-même. Voir [ci-dessous](#compilations-optiscaler-personnalisées). |

- Changer la version désinstalle la version actuelle ; cliquez sur Installer pour la nouvelle.
- **Version** : conserve un jeu sur une version plus ancienne, ou laissez-le sur **Dernière (mise à jour auto)**. Les jeux épinglés ne sont pas mis à jour.
- **Ligne de version** : affiche la version installée et la dernière version. **Vérifier maintenant** interroge GitHub immédiatement, et **Mettre à jour** l’installe en conservant vos paramètres.
- **Supprimer les anciennes compilations Nightly** (Paramètres → Composants → OptiScaler, Désactivé par défaut) : chaque compilation Nightly occupe 200 à 300 Mo. Activez cette option pour supprimer automatiquement les anciennes.

### OptiScaler ⚙

Les paramètres sont écrits directement dans le fichier `OptiScaler.ini` du jeu. Tant qu’OptiScaler n’est pas installé, seuls la version et le nom de la DLL peuvent être modifiés.

| Partie | Contenu |
|---|---|
| **Préréglages** | Configurations prêtes à l’emploi : **Real DLSS FG**, **DLSS Enabler FG**, **UMFG XeFG** (génération d’images XeSS jusqu’à 6x via Universal MFG Unlocker ; DirectX 12, pas sur Stable) et **ANR FG** (génération d’images Apex Neural Rendering, bêta ; nécessite Nightly ou une compilation basée dessus, et un jeu avec DLSS génération d’images). Plus quatre emplacements personnels : **Enregistrer** stocke les paramètres actuels, et un emplacement les applique à n’importe quel jeu. |
| Paramètres principaux | **Version d’OptiScaler**, **API de mise à l'échelle**, **Mise à l'échelle**, **Limite de fréquence d’images**, **Usurpation DXGI** (Auto, true ou false ; essayez false si un jeu se comporte mal) et **Nom de la DLL**. |
| **Charger en tant qu’ASI** | Renomme OptiScaler en `OptiScaler.asi` afin qu’un chargeur ASI (tel qu’ASI Loader dans Extras) le charge, laissant des noms comme `dxgi.dll` libres pour ReShade ou d’autres mods. Les installations et mises à jour conservent ce nom, et le nom de la DLL est grisé tant que c’est activé. RHI vous avertit lorsque le jeu n’a pas encore de chargeur ASI. |
| **Génération d’images** | Gén. d’images activée, Streamline/DLSS Enabler et sa version, Entrée Gén. d’images, Sortie Gén. d’images, Remplacement Nvngx Gén. d’images (liste aussi des fournisseurs personnalisés tels qu’ANR FG), Correctif HUD et options Reflex. Nightly, DLSS NR, F5 et compilations basées dessus. |
| **Paramètres supplémentaires** | Préréglage DLSS SR, Préréglage DLSS RR, Échelle de rendu, Désactiver Flip Metering. |
| **Engine.ini** (jeux Unreal) | Dilated Motion Vectors, FSR Crash Fix, FSR-FG Swapchain, Module de Mise à l'échelle. |
| **Rendu Neural** (compilations NR) | Version de la bibliothèque d’exécution RN, RN activé, Exécuter avant SR, Passes, Échelle de travail, Appliquer à l’image finale. |
| **Tout mettre à jour** | Inclure ou Exclure. |
| **Tous les paramètres** | Chaque paramètre du fichier `OptiScaler.ini` du jeu, avec les options listées par cette compilation. Choisissez une section ou recherchez ; survolez un paramètre pour sa description. Rien n’est écrit tant que vous n’appuyez pas sur **Appliquer**, et l’ancien ini est d’abord sauvegardé. |
| **Enregistrer l’ini...** / **Charger un ini enregistré...** | Enregistrez l’ini du jeu sous n’importe quel nom, puis chargez-le dans n’importe quel jeu. Le jeu continue de l’utiliser après une réinstallation ou une mise à jour. |
| **Remplacer par une copie vierge...** | Remplace l’ini du jeu par une copie vierge de votre modèle (demande confirmation d’abord). |

Les changements que vous appliquez sont enregistrés pour le jeu et réécrits lorsqu’OptiScaler est réinstallé, mis à jour ou basculé vers une autre version.

### Compilations OptiScaler personnalisées

1. Ouvrez **Paramètres → Composants → Compilations OptiScaler personnalisées**.
2. Ajoutez la compilation :
   - **Ajouter un lien** : collez un lien de téléchargement direct (un fichier de publication GitHub, une pièce jointe Discord via clic droit › Copier le lien, ou n’importe où ailleurs).
   - **Ajouter un fichier** : un zip, 7z ou rar contenant une compilation, ou juste un fichier `OptiScaler.dll`.
   - **Ajouter un dossier** : un dossier contenant une compilation décompressée.
   - Ou glissez le fichier sur RHI.
3. Cochez **DLL DLSS NR** s’il s’agit d’un fork de Rendu Neural, afin que RHI installe aussi la DLL NR de NVIDIA et affiche les paramètres de Rendu Neural.
4. Choisissez la compilation comme version dans OptiScaler ⚙ d’un jeu, ou comme votre Version par défaut.

RHI ne met jamais à jour les compilations personnalisées. Lorsqu’une nouvelle version sort, utilisez **Remplacer** sur la compilation et RHI propose de mettre à jour les jeux qui l’utilisent. N’ajoutez que des compilations provenant de personnes de confiance.

### Modèles et désinstallation

RHI fournit 12 modèles d’ini (NVIDIA, AMD/Intel avec entrées DLSS, et AMD/Intel sans, pour Stable, Nightly, DLSS NR et F5) dans `%LOCALAPPDATA%\RHI\inis\`. Modifiez-les librement ; RHI ne les écrase jamais.

La désinstallation supprime tout ce qu’OptiScaler a installé et restaure les originaux, y compris les fichiers DLSS. Les fichiers d’autres mods dans son dossier `plugins` restent intacts.

## Unity Upscaler Bridge

[Unity Upscaler Bridge](https://github.com/cdozdil/UnityUpscalerBridge) par cdozdil est un module pour OptiScaler. OptiScaler peut seulement remplacer une mise à l'échelle que le jeu possède déjà, et de nombreux jeux Unity n’ont que le TAA, voire aucun TAA. La passerelle confie l’anticrénelage du jeu à OptiScaler, ce qui permet d’y utiliser DLSS, FSR ou XeSS. Sa ligne, **Unity Bridge**, se trouve sous OptiScaler dans les Extras et n’apparaît que dans les jeux Unity.

- **Nécessite** : un jeu 64 bits créé avec Unity 2019 ou plus récent, avec OptiScaler installé. DirectX 11, DirectX 12 et Vulkan.
- **À quoi s’attendre** : de nombreux jeux obtiennent le DLAA (un meilleur anticrénelage à la résolution native) plutôt que davantage d’IPS. Cliquez sur **Info** pour voir la liste des jeux testés et le réglage que chacun nécessite.
- **Jeux en ligne** : ne l’utilisez pas dans les jeux avec anti-cheat.

1. Installez **OptiScaler**, puis cliquez sur **Installer** sur **Unity Bridge**.
2. Lancez le jeu et choisissez **TAA** dans ses paramètres graphiques (ou DLSS / FSR s’il les propose). S’il n’a pas de TAA, réglez **Forcer le TAA** sur **Activé** dans le **⚙**.
3. Ouvrez le menu d’OptiScaler et choisissez la mise à l'échelle. L’onglet **Unity Bridge** y indique ce qu’il a trouvé et s’il fonctionne. OptiScaler Stable 0.9.5 et les versions antérieures n’ont pas cet onglet : utilisez plutôt le ⚙.

**Unity Bridge ⚙** : **Forcer le TAA**, **Échelle de rendu** (plus d’IPS, certains jeux seulement), **Mouvement des objets** (en cas de traînées), **Lisser les transparences**, **Reflex** et **Hudless**. **Auto** utilise les réglages prévus par l’auteur pour le jeu. Les paramètres sont enregistrés dans `UnityUpscalerBridge.ini` à côté du module.

RHI maintient le module à jour et ne remplace jamais vos paramètres. Ils sont également conservés lorsque vous changez de version d’OptiScaler. Retirer OptiScaler retire aussi la passerelle.

## Outils de génération d’images

### De quel outil ai-je besoin ?

| Votre situation | Utiliser |
|---|---|
| RTX 50 et le jeu dispose du DLSS Génération d’images | Rien dans Extras : utilisez [Génération multi-images](#génération-multi-images-rtx-série-50) |
| Le jeu n’a **aucune** génération d’images | **HSF** (cartes RTX) ou **RTX Encore** |
| RTX 40 et vous voulez 3x ou plus | **Universal MFG Unlocker** ou **MFG Unlock** |
| RTX 20 ou 30 et la Génération d’images DLSS du jeu est grisée | **DLSSG for SM86**, **Universal MFG Unlocker** ou **MFG Unlock** |
| Carte AMD, Intel ou GTX, jeu DirectX 12 avec DLSS Génération d’images | **DLSS Enabler**, ou OptiScaler |

### HSF

[HSF](https://github.com/Capt-Hunter/HSF) (Hunter’s Sloppy Frames, par Capt-Hunter) est une extension ReShade qui ajoute la génération d’images, jusqu’à 6x, aux jeux qui n’en ont pas. Elle prend en charge **DLSS-G** de NVIDIA, **XeMFG** d’Intel et, en option, **ANR** d’Apex Compute.

- **Nécessite** : une carte RTX 20 ou plus récente (HSF débloque lui-même les RTX 20, 30 et 40, ce qui est expérimental ; si vous ajoutez Universal MFG Unlocker, HSF lui laisse le relais), ReShade avec support des extensions, et un jeu DirectX 9, 11, 12 ou Vulkan (Vulkan : 64 bits uniquement). Les jeux OpenGL fonctionnent aussi, en 32 bits et 64 bits, avec une version de HSF postérieure à 0.12 : c’est expérimental, et le jeu doit tourner en mode fenêtré ou sans bordures. Pas pour les jeux avec DXVK installé, ni pour les jeux avec anti-cheat en ligne.

**Installation et utilisation**

1. Cliquez sur **Installer** sur la ligne HSF.
2. RHI installe l’extension, les fichiers Streamline et de génération d’images de HSF, `HSF.ini`, son shader et iMMERSE LaunchPad, et active l’extension intégrée Generic Depth de ReShade pour le jeu. Les jeux DirectX 12 sont configurés avant le premier lancement, il n’y a donc pas besoin de redémarrer.
3. Si un jeu DirectX 12 dispose de sa propre Génération d’images DLSS, laissez-la activée et désactivez la limite d’IPS du jeu (HSF définit toujours le multiplicateur). Dans le jeu, ouvrez ReShade (Home), allez dans l’onglet **HSF**, activez **FRAME GEN** et choisissez le multiplicateur.

**HSF ⚙** : la version installée, **Moteur de génération d’images** (**DLSS-G**, **XeMFG** ou **ANR** une fois installé ; HSF 0.14+ change de moteur à chaud depuis son menu en jeu, sans redémarrage dans la plupart des jeux), les **fichiers ANR** en option (télécharge ANR FG d’Apex Compute, au code source fermé, dans `HSF_anr` à côté de `HSF.ini`, maintient à jour les copies installées par RHI en préservant `nr_fg.ini`, et ne touche pas aux copies manuelles de `HSF_anr` lors des mises à jour et des désinstallations), la configuration DirectX 12, les **Touches** en jeu (gén. d’images marche/arrêt, multiplicateur, superposition marche/arrêt, et coin de la superposition, qui déplace la superposition de HSF vers le coin suivant de l’écran) et **iMMERSE LaunchPad** activé ou désactivé. Les touches pour tous les jeux se trouvent dans Paramètres → Composants → **HSF**. Également configurable dans `RHI.Cli` / MCP (`component-config hsf <game> --anr install|remove`).

**HSF Monitor** : la fenêtre de statistiques de HSF, ouverte depuis le menu de HSF dans le jeu. RHI ne peut pas retirer HSF d’un jeu tant que la fenêtre associée à ce jeu est ouverte ; fermez-la d’abord. Vos sessions enregistrées sont conservées lorsque HSF est retiré.

**Compilations de test** : déposez le zip d’une compilation HSF sur RHI et choisissez le jeu. RHI l’installe comme une version officielle, conserve vos paramètres et la laisse en place jusqu’à la prochaine version de HSF.

**Reflex 2** (HSF 0.13+, bêta) : dans les jeux DirectX 12 avec DLSS, HSF peut tourner chaque image selon vos entrées de souris ou de manette les plus récentes juste avant son affichage (fonctionne avec DLSS-G, XeMFG et ANR à partir de la 0.14). Il a besoin du `nvngx_latewarp.dll` de NVIDIA, que HSF n’inclut pas ; RHI le place donc là où le jeu le lit (le dossier Streamline du jeu s’il contient DLSS, sinon le dossier DLSS du jeu). Une copie déjà présente dans le jeu n’est jamais remplacée. Activez **REFLEX 2 BETA** dans le menu de HSF. Le ⚙ de HSF indique où se trouve le fichier. Si vous utilisez ReLimiter avec Reflex 2, assurez-vous que ReLimiter est en version 4.1.17 ou ultérieure.

RHI maintient HSF à jour dans les jeux où il l’a installé, en reportant vos paramètres.

### RTX Encore

[RTX Encore](https://github.com/SilyNoMeta/rtx-encore) ajoute la génération d’images (2x à 6x), Smooth Motion et le Rendu Neural sur les cartes RTX 20, 30 et 40, dans les jeux DirectX 11, 12 et Vulkan avec ou sans DLSS. Pas besoin de ReShade. Son code source est fermé.

1. Cliquez sur **Installer** et choisissez un nom de DLL. RHI liste le nom recommandé pour le jeu en premier.
2. Dans les jeux sans DLSS, RHI ajoute les fichiers NVIDIA dont RTX Encore a besoin (jamais par-dessus ceux du jeu), et les supprime avec lui.
3. Configurez-le dans son ⚙ avant le lancement, ou dans son menu en jeu (Inser).

**RTX Encore ⚙** : six emplacements nommés de **préréglages** partagés par tous les jeux (**Enregistrer actuel**, **Appliquer**), puis Génération d’images, XeFG, **Jeux sans DLSS**, Mise à l'échelle, Smooth Motion, Rendu Neural et Compatibilité. Les paramètres sont enregistrés dans le fichier `rtx-encore.jsonc` du jeu.

**Fichiers Intel du jeu** (dans le ⚙) : **Remplacer** place les fichiers XeSS plus récents d’Intel (`libxess.dll`, `libxess_fg.dll`, `libxell.dll`) dans le jeu, dont la mise à l'échelle XeSS et XeFG de RTX Encore ont besoin. **Conserver** remet les fichiers propres au jeu et n’y touche pas, pour les jeux dont le lanceur vérifie ses fichiers. Wuthering Waves utilise Conserver par défaut.

RTX Encore avertit lorsque ReShade est installé en tant que `dxgi.dll`, cas où son menu en jeu peut ne pas s’ouvrir.

### DLSS Enabler

Génération multi-images (2x à 6x) sur n’importe quelle carte graphique DirectX 12 (NVIDIA GTX et RTX, AMD, Intel Arc) dans les jeux DirectX 12 disposant du DLSS Génération d’images. OptiScaler l’inclut déjà, il n’est donc pas proposé tant qu’OptiScaler est installé.

- En jeu : **~** ouvre son menu, **Inser** ouvre le menu OptiScaler intégré, **Ctrl+1** à **Ctrl+6** changent le multiplicateur.
- **⚙** : ses paramètres de génération d’images et de la superposition, enregistrés dans `dlss-enabler.ini`. Modifiez-les jeu fermé.

### Universal MFG Unlocker

[Universal MFG Unlocker](https://github.com/dashdogy/MFG-Unlocker) (anciennement RTX 40 MFG Unlock) apporte la Génération multi-images DLSS, jusqu’à 6x, aux cartes RTX 20, 30 et 40 dans les jeux avec DLSS Génération d’images, plus la génération d’images XeSS (XeMFG). DirectX 12 et Vulkan.

- Avec OptiScaler Nightly, F5 ou DLSS NR installé, il s’installe en tant que module OptiScaler sans nom à choisir. OptiScaler Stable n’est pas pris en charge par le mod.
- Appuyez sur **Retour arrière** (Backspace) dans le jeu pour ouvrir son menu.
- **Jeux sans DLSS** : dans les jeux DirectX 11 et 12 en 64 bits sans DLSS Génération d’images, le mod ajoute lui-même la mise à l'échelle DLSS, le DLAA et la génération d’images (cartes RTX ; les autres cartes obtiennent XeMFG). RHI ajoute les fichiers NVIDIA nécessaires, y compris les versions les plus récentes de DLSS et de DLSS Génération d’images. Choisissez **DLAA** dans le menu du mod avant de le retirer, sinon certains jeux restent à la résolution inférieure.
- **⚙** : génération d’images XeSS, **RTX Hair** (RTX 30 et 40) et **DLSS 5**.

### MFG Unlock

[MFG Unlock](https://github.com/mavismmg/MFGAdaUnlock-RenoDx) (anciennement MFG Ada Unlock) apporte la génération multi-images DLSS (3x à 6x) aux RTX 40, la génération d’images DLSS aux RTX 20 et 30 (expérimental) et la génération multi-images XeSS aux RTX 20 à 50. Dans les jeux DirectX 11, DirectX 12 et Vulkan en 64 bits, RHI l’installe comme extension ReShade lorsque ReShade est présent, ou comme **DLL autonome** (sans ReShade) dans le cas contraire ; les jeux DirectX 9 et 11 en 32 bits bénéficient d’une prise en charge expérimentale via un programme auxiliaire (avec DXVK).

- **⚙ → Méthode d’installation** : basculez entre l’extension ReShade et la DLL autonome, renommez la DLL autonome (`winmm.dll`, ou `version.dll` sous Vulkan) ou ajustez le **Micro-tremblement sous-pixel**.
- **⚙ → Génération d’images** : la méthode (DLSS-G ou les modes XeMFG) et **Ajouter la génération d’images** (expérimental), qui ajoute la génération d’images aux jeux sans Génération d’images DLSS intégrée (RHI déploie automatiquement les fichiers NVIDIA Streamline et DLSS).
- **⚙ → DLSS 5** : exécute le rendu neural DLSS 5 de NVIDIA dans les jeux DirectX 12 et Vulkan en 64 bits. RHI place `nvngx_dlssnr.dll` à côté de l’exe du jeu pour cela. Redémarrez le jeu une fois après l’avoir activé ; **Ctrl+F8** l’active et le désactive ensuite en jeu.
- **⚙ → Frame Warp** (expérimental) : NVIDIA Reflex 2 Frame Warp tourne chaque image selon votre dernier mouvement de souris juste avant son affichage. Pour les jeux DirectX 12 avec DLSS sur les cartes RTX. RHI place pour cela `nvngx_latewarp.dll` à côté du mod. Les bords peuvent baver lors des rotations rapides, et tous les jeux ne fonctionnent pas.

### DLSSG for SM86

Anciennement appelé **20/30 FG Unlock**. Dans **Extras → Jeux avec DLSS Gén. d’images**, choisissez **DLSSG for SM86**. Ses paramètres proposent DLSS jusqu’à 6X ou XeSS exécuté sur CUDA jusqu’à 4X, dans la limite permise par le jeu. Avant l’installation, RHI vérifie la présence d’un GPU RTX pris en charge, la version du pilote et la planification de GPU Windows. Vous pouvez continuer après un avertissement.

RHI enregistre la configuration lors de la désinstallation. Une réinstallation dans le même dossier de jeu restaure les paramètres pris en charge par-dessus les valeurs par défaut les plus récentes. Un fichier INI déjà présent dans le jeu est prioritaire.

[DLSSG for SM86](https://github.com/sdli1995/dlssg_for_sm86) active la Génération d’images DLSS grisée d’un jeu sur RTX 20 et 30 (les RTX 40 et 50 fonctionnent aussi). DirectX 12 uniquement. Nécessite le pilote NVIDIA R580 ou ultérieur et la planification de GPU à accélération matérielle activée dans Windows. Son code source est fermé.

- Commencez par `version.dll` ; si la génération d’images n’apparaît pas dans le jeu, essayez le nom suivant.
- **⚙** : Génération d’images activée/désactivée, Moteur (DLSS ou XeSS), Images max. (2X à 6X), Préréglage, Niveau de vitesse, **Super Resolution** (y compris Auto Performance, Auto Precision, M-PERF et L-PERF), **Ray Reconstruction** (Désactivé, Performance, Mixte) et Niveau de journalisation. Les paramètres sont conservés lorsque le mod est mis à jour.

## BFI Presenter

[BFI Presenter](https://github.com/artzox/BFI-Presenter) par artzox ajoute l’insertion d’images noires (black frame insertion) pour un mouvement plus net sur les écrans à taux de rafraîchissement fixe. Il scintille par conception. Il s’installe par jeu, depuis **Extras → Netteté du mouvement**.

- **Nécessite** : un taux de rafraîchissement fixe (G-SYNC / VRR désactivé) et aucun limiteur de frames. Les jeux DirectX 9, 11 et 12 et OpenGL utilisent une extension ReShade ; les jeux Vulkan et DXVK utilisent une couche Vulkan.

1. Cliquez sur **Installer**. RHI choisit la bonne version pour le jeu.
2. Ouvrez son **⚙**. **Configuration de ce jeu** liste tout ce qui fait obstacle, chacun avec un **Corriger** en un clic (G-SYNC désactivé, synchronisation verticale activée, aucune limite d’IPS, performances maximales).
3. Réglez **Strobe** et les autres options dans le ⚙.

**Priorité GPU** : donner au présentateur une priorité GPU temps réel évite le scintillement lors des moments lourds pour le GPU. Cliquez sur **Autoriser pour mon compte** (une invite administrateur, puis déconnectez-vous de Windows et reconnectez-vous), puis réglez **Priorité GPU du présentateur**.

## HDR Bridge

[HDR Bridge](https://github.com/danyalziakhan/hdrbridge) par Danyal Zia Khan est destiné aux **écrans SDR**. Il indique au jeu qu’un écran HDR est connecté, si bien que le jeu active sa sortie HDR, puis remappe le ton de l’image vers le SDR avec sa propre courbe réglable. Il s’installe par jeu, depuis **Extras → HDR sur écrans SDR**. Il n’est pas conçu pour les écrans qui affichent eux-mêmes le HDR.

- **Nécessite** : un jeu DirectX 11 ou 12 en 64 bits avec ReShade (pas le canal **Sans extensions**). Pas pour les jeux Vulkan, OpenGL ou DXVK.

1. Cliquez sur **Installer**. RHI place l’extension à côté de ReShade et l’ajoute à `LoadFromDllMain` dans le `ReShade.ini` du jeu, ce dont HDR Bridge a besoin.
2. Démarrez le jeu, utilisez le plein écran et activez le HDR dans les paramètres d’affichage du jeu.
3. Choisissez un rendu dans le **⚙** (**Préréglage**), ou dans l’onglet **HDR Bridge** de la superposition de ReShade, qui contient tous les paramètres.

**HDR Bridge ⚙** : **Mappage tonal** (activé ou désactivé), **Préréglage** (Standard, Vivid, Contrast, Cinematic, Bright, Soft, Reference) et **Plein écran sans bordures**. Les paramètres sont enregistrés dans `hdrbridge.cfg` à côté de l’extension. Dans les jeux qui utilisent une chaîne d’échange HDR10, la superposition de ReShade semble délavée : dans l’onglet Paramètres de ReShade, réglez **Overlay color space** sur **SDR**.

RHI compile HDR Bridge depuis son code source et le maintient à jour. **✕** retire l’extension, son `hdrbridge.cfg` et son entrée `ReShade.ini`.

## DXVK et dgVoodoo2

### DXVK

[DXVK](https://github.com/doitsujin/dxvk) fait tourner les jeux DX8 à DX11 via Vulkan. Combiné au fork HDR de Lilium, il offre aux anciens jeux une sortie HDR scRGB.

- Proposé sous **Extras → Mises à niveau d’API** sur les jeux DX8, DX9, DX10 et DX11 qui n’utilisent pas déjà DX12 ou Vulkan.
- Bloqué dans les jeux figurant sur la liste anti-cheat de RHI.
- Non proposé tant que le [mod moteur Source](#jeux-sous-moteur-source) de RenoDX est installé.

**DXVK ⚙** :

- **Variante** : **Lilium HDR** (par défaut), **Développement** ou **Stable**.
- **Préréglage Lilium** : de **Le plus sûr** (très compatible) à **Expérimental** (meilleur HDR, plus susceptible de causer des problèmes).
- **Déployer dxvk.conf**.
- **Pipelines DirectX 8** (non publié, DXVK Stable 3.2.1). Laissez **Suivre DXVK** sélectionné ou essayez **Réduire les saccades à la première utilisation** si le jeu se fige lorsqu’un effet apparaît pour la première fois. Cela peut réduire la fréquence d’images soutenue. Le changement s’applique au prochain lancement de ce jeu. RHI ne modifie ni les fichiers `dxvk.conf` personnalisés ni la version de DXVK installée.
- **Préférer Swapchain DXGI** et **DXVK en tant que natif** : paramètres NVIDIA de méthode de présentation.

Lorsque DXVK est installé, ReShade passe sur la couche Vulkan et le tag d’API du jeu change (par exemple `DX9 / VLK`). **✕** restaure ReShade et l’API d’origine. Fermez le jeu avant de désinstaller.

### dgVoodoo2

[dgVoodoo2](https://github.com/dege-diosg/dgVoodoo2) fait tourner les jeux DX9 via DX11. Il est proposé sur les jeux DX9 et installé automatiquement par Luma et DLSS5 Feeder là où c’est nécessaire. Son ⚙ dispose d’un sélecteur de **Version**.

**Anciens jeux.** Sous **Extras → Mises à niveau d’API → Conversion d’API**, choisissez l’EXE du jeu et son API graphique d’origine. Pour les jeux DirectDraw, Direct3D anciens, DirectX 8 et Glide pris en charge, choisissez dgVoodoo2 avec une sortie DirectX 11 ou 12. Les jeux DirectX 8 peuvent aussi utiliser d3d8to9 pour une sortie DirectX 9 ou l’option **DXVK** distincte pour Vulkan. Installez un seul convertisseur à la fois.

Examinez la liste des fichiers, puis choisissez **Télécharger et installer** ou **Utiliser un fichier local...** pour un ZIP dgVoodoo2 ou une DLL d3d8to9 d’origine. Pour [NR Nexus](#utiliser-nr-nexus), RHI 2.9.7.7 ou plus récent peut à la place proposer le convertisseur compatible dans le cadre de son installation. Pour changer ou retirer le convertisseur, désinstallez Bridge s’il est présent et ouvrez **Gérer** sur la même ligne.

## DLL personnalisées

Placez vos propres DLL (des mods que RHI n’installe pas, tels que Special K) dans vos jeux via RHI.

1. Déposez les DLL dans le dossier de DLL personnalisées de RHI : Paramètres → Outils & Maintenance → **DLL personnalisées**, ou le ⚙ de la ligne **DLL personnalisées** dans les Extras d’un jeu.
2. Dans **Extras → DLL personnalisées** du jeu, choisissez lesquelles y placer et le nom sous lequel chacune est installée (par exemple `SpecialK64.dll` en tant que `dxgi.dll`). Plusieurs peuvent aller dans un même jeu.

- RHI conserve le fichier propre au jeu et le remet en place lorsque vous en retirez une, et aucun autre composant n’écrase une DLL personnalisée.
- Déposez un fichier plus récent portant le même nom dans le dossier et RHI le met à jour dans chaque jeu où il se trouve. Les copies que vous avez remplacées ou supprimées à la main ne sont pas touchées.
- Fichiers DLL uniques uniquement.

## Anti-Deadzone

Utilisez **Extras → Manette → Anti-Deadzone** lorsque les petits mouvements de stick ne produisent aucun effet dans un jeu hors ligne. Ce composant adapte [Anti-Deadzone Manager de RicardoMercy](https://github.com/RicardoMercy/Anti-Deadzone-Manager) pour RHI. Vous pouvez fermer RHI après la configuration. Évitez les jeux avec anti-cheat.

1. Fermez le jeu. Sélectionnez **Installer Anti-Deadzone**. RHI inspecte l’exécutable du jeu et suggère la DLL correspondante : `xinput1_4.dll` / `xinput1_3.dll` / `xinput9_1_0.dll` pour les jeux XInput, `dinput8.dll` pour les jeux DirectInput 8 (prend en charge les dispositions DirectInput Sony DualSense/DualShock 4 et Xbox/génériques tout en laissant les claviers et les souris intacts), ou `version.dll` pour Windows.Gaming.Input et les manettes **DualSense / DualSense Edge / DualShock 4** natives (USB et Bluetooth, Raw Input et HID). Un nom de DLL déjà utilisé est laissé tel quel.
2. Augmentez progressivement l’anti-deadzone du stick que vous souhaitez ajuster. À zéro, le stick reste inchangé. Si la caméra ou le personnage se met à bouger tout seul, augmentez la marge (buffer) de ce stick. Cercle utilise la distance par rapport au centre. Croix et Carré utilisent le même calcul par axe dans cette version.
3. Confirmez l’installation, lancez le jeu, puis ajustez en direct depuis l’engrenage ou la **Superposition de RHI**. Désactivez le traitement pour comparer. Réinitialiser remet le réglage à zéro sur les deux sticks.
4. Définissez vos valeurs globales par défaut préférées (forme, anti-zone morte gauche/droite et tampon) dans **Paramètres → Divers** (sous **Mods**), avec un bouton **Appliquer à tous les jeux installés** pour mettre à jour les installations existantes. Anti-Deadzone peut également être ajouté aux **préréglages Optimiser**.
5. Pour changer de DLL, fermez le jeu, désinstallez puis réinstallez. La désinstallation retire le proxy et son profil local. Si un autre mod a remplacé la DLL, RHI la laisse en place.

## Gyro4All (visée gyroscopique à la manette)

[Gyro4All](https://github.com/gfgerard/Gyro4All) par gfgerard permet au gyroscope de votre manette de viser avec la caméra en complément des sticks. Uniquement pour les **jeux solo hors ligne**.

1. Ouvrez **Extras → Manette → Gyro4All** et sélectionnez son engrenage de paramètres.
2. Choisissez le nom de la DLL : `winmm.dll`, `version.dll` ou `gyro4all.asi` (nécessite un chargeur ASI).
3. Cliquez sur **Installer**. **Jeux pris en charge** ouvre la liste de jeux de Gyro4All.

- Une icône de manette apparaît à côté du tag 32 bits / 64 bits du jeu.
- Vos paramètres Gyro4All sont conservés lorsqu’il est mis à jour, y compris via Tout mettre à jour.
- Vous avez déjà une copie dans le jeu ? **Gérer avec RHI** l’adopte.
- Certains jeux embarquent un ancien environnement d’exécution Visual C++ qui empêche Gyro4All de se charger (par exemple *Alan Wake 2*). RHI propose de renommer ces fichiers (**Les renommer**) et les remet en place lorsque vous désinstallez.

---

# Partie 8 : Expérimental

La section **Expérimental** regroupe des fonctionnalités récentes qui ne sont pas encore entièrement testées. Attendez-vous à quelques imperfections, et retirez un élément si un jeu se comporte mal. Chacun indique ce dont il a besoin avant que vous ne l’installiez, et se retire proprement. Ils sont réservés **uniquement au solo** et sont bloqués dans les jeux figurant sur la liste anti-cheat de RHI. Fermez le jeu avant d’en installer ou d’en retirer un.

## URTI (réflexions tracées par rayons)

[URTI](https://github.com/Skynizz/URTI) par Skynizz ajoute des réflexions aux jeux DirectX 12 qui n’en ont pas : flaques, rues mouillées, fenêtres et sols polis. Il existe en deux versions, et RHI choisit celle qui convient au jeu (vous pouvez la changer dans le **⚙**, sous **Version**) :

- **Unreal Engine** (v109) : occlusion ambiante et réflexions, dessinées juste avant la mise à l'échelle du jeu. Fonctionne mieux avec DLSS activé. Son auteur a testé Stellar Blade et The Blood of Dawnwalker.
- **Autres jeux** (v108) : réflexions tracées par rayons, conçues pour Red Dead Redemption 2.

À savoir :

- **Nécessite** : un jeu DirectX 12 en 64 bits et ReShade 6.8 ou ultérieur avec support des extensions. La version pour les autres jeux nécessite aussi une carte ray tracing (NVIDIA RTX 20 ou plus récente, AMD RX 6000 ou plus récente).
- **C’est un travail en cours** : dans les autres jeux, il peut ne fonctionner qu’en partie ou ne rien afficher. Il ne s’affiche pas tant que HSF est présent dans le même jeu ; RHI vous avertit.

1. Ouvrez **Expérimental → Ray Tracing** et cliquez sur **Installer** sur URTI. RHI l’installe et l’active.
2. Lancez le jeu. **Ctrl+F7** (Unreal Engine) ou **F7** (autres jeux) l’active et le désactive.
3. Dans les jeux Unreal Engine, les paramètres d’URTI se trouvent dans sa propre fenêtre, dans le menu de ReShade. Dans les autres jeux, ils sont dans le **⚙**, avec **Utiliser le profil de RHI** pour revenir aux valeurs recommandées.

## FrameWarp (reprojection)

[FrameWarp](https://github.com/xPoiler/Reshade-Asynchronous-Reprojection) (XPAR) par xPoiler rend les rotations et les déplacements aussi fluides que le taux de rafraîchissement de votre écran, quelle que soit la fréquence d’images du jeu. À chaque rafraîchissement, il reprojette la dernière image du jeu vers la position actuelle de la caméra, et sa propre génération d’images garde aussi les personnages en mouvement fluides.

- **Nécessite** : un jeu DirectX 11, DirectX 12 ou Vulkan en 64 bits et ReShade avec support des extensions. Utilise le DLSS ou le FSR du jeu lorsqu’il en dispose.
- **Ce qui le gêne** : tout limiteur d’IPS (ReLimiter, Display Commander ou la limite NVIDIA), la planification GPU désactivée, ou un environnement d’exécution Visual C++ manquant. RHI vous avertit pour chacun avant l’installation, et peut désactiver la limite NVIDIA pour le jeu.

1. Ouvrez **Expérimental → Reprojection** et cliquez sur **Installer** sur FrameWarp.
2. Lisez les avertissements, puis **Installer quand même**.
3. Pour les jeux Unreal Engine avec DLSS, RHI ajoute deux options de lancement aux arguments de lancement du jeu dans RHI. Si vous lancez le jeu depuis Steam, copiez-les également dans les options de lancement de Steam (le ⚙ dispose de **Copier les options de lancement**).
4. Lancez le jeu en **fenêtre sans bordures** et utilisez l’onglet **XPAR** dans la superposition de ReShade.

Sur les cartes NVIDIA, son ⚙ peut aussi ajouter **NVIDIA Latewarp** (Reflex 2 Frame Warp).

## Reflex2Warp (NVIDIA Reflex 2 Frame Warp)

[Reflex2Warp](https://github.com/JeanueOW/reflex2warp) par JeanueOW apporte le NVIDIA Reflex 2 Frame Warp aux jeux qui utilisent DLSS mais qui n’ont jamais été livrés avec. Entre les images du jeu, la caméra suit votre souris, votre manette et vos déplacements au taux de rafraîchissement de votre écran, si bien que tourner reste fluide même à 30 IPS. Il fonctionne avec le DLSS Génération d’images et garde le HUD immobile là où il le peut.

- **Nécessite** : un jeu DirectX 12 en 64 bits avec DLSS, une carte GeForce RTX, et ReShade 6.8 ou ultérieur avec support des extensions.
- **Uniquement en solo.** Il intercepte les bibliothèques NVIDIA du jeu, ce qui peut entraîner un bannissement d’un compte en ligne.
- **FrameWarp ou Reflex2Warp, pas les deux** : ils font le même travail. RHI vous avertit si l’autre est installé.

1. Ouvrez **Expérimental → Reprojection** et cliquez sur **Installer** sur Reflex2Warp. RHI ajoute l’extension, son utilitaire de souris et le fichier Frame Warp de NVIDIA (`nvngx_latewarp.dll`), qui est placé à côté du DLSS du jeu.
2. Dans le jeu, activez **DLSS** et utilisez une **fenêtre sans bordures**.
3. Faites tourner la caméra avec la souris quelques fois pour qu’il puisse mesurer votre sensibilité. Si la rotation semble incorrecte, appuyez sur **F9**, tournez exactement à 360 degrés et appuyez de nouveau sur **F9**.

**F8** l’active et le désactive. Le **⚙** contient les paramètres principaux ; les autres se trouvent dans la superposition de ReShade sous **Extensions → Reflex2Warp**. Avec le DLSS Génération d’images, essayez **Presentation → In the game's frames**.

## CRCGI (illumination globale)

[CRCGI](https://github.com/FlibbertigibbetLollygagger/CRCGI-Compensated-Radiance-Cascade-SSGI) par FlibbertigibbetLollygagger ajoute de la lumière indirecte et des ombres de contact douces : la lumière des surfaces éclairées se reflète sur tout ce qui les entoure. C’est un effet ReShade disponible en deux versions : **compute** (plus rapide) et **pixel shader** (fonctionne partout). RHI en choisit une par jeu ; vous pouvez la changer dans le **⚙**.

- **Nécessite** : ReShade 6.9 ou ultérieur, et un jeu DirectX 10, 11 ou 12, Vulkan ou OpenGL, en 32 ou 64 bits. Les jeux DirectX 9 nécessitent d’abord l’installation de DXVK.

1. Ouvrez **Expérimental → Illumination globale** et cliquez sur **Installer** sur CRCGI. RHI le configure et l’active.
2. Son **⚙** contient les paramètres principaux : **Lumière** (intensité, occlusion, rebond, lumière du ciel) et **Qualité et vitesse**. **Réinitialiser aux valeurs par défaut de CRCGI** annule vos modifications.
3. Tout le reste se trouve dans la superposition de ReShade, sous **CRCGI**. Avec le support des extensions, son extension se trouve sous **Extensions**, où vous pouvez aussi empêcher l’effet de toucher à l’interface du jeu.

---

# Partie 9 : Jouer à vos jeux

## Lancer les jeux

**Façons de lancer** : **▶ Lancer**, double-clic sur un jeu, **Y** sur une manette, le menu de la barre système, la jump list de la barre des tâches, ou un raccourci bureau créé avec **Créer un raccourci bureau** (clic droit sur un jeu). Les raccourcis passent par RHI, afin que la commutation HDR et de résolution ait toujours lieu.

**Comment RHI démarre un jeu.** Il utilise la première de ces méthodes qui s’applique :

1. Votre **Exécutable de lancement** dans [Paramètres du jeu ⚙](#paramètres-du-jeu-).
2. Un exe défini par le manifeste distant de RHI.
3. **Steam** : via Steam, afin que sa superposition et le suivi du temps de jeu fonctionnent.
4. **Epic** : via le lanceur Epic Games. Lorsque vous avez défini des arguments de lancement ou un exe de lancement, RHI démarre d’abord le lanceur en arrière-plan, puis l’exe du jeu.
5. **Xbox / Game Pass** : via l’entrée Windows de l’application.
6. Sinon, le plus grand `.exe` du dossier du jeu (en ignorant les désinstalleurs, installateurs anti-cheat, rapporteurs de plantage, lanceurs et autres programmes auxiliaires).

Pendant que le jeu tourne, sa ligne est verte.

**Minimiser pendant qu’un jeu tourne** (Paramètres → Lancement & préréglages → Lorsqu’un jeu démarre) : RHI se minimise lorsque vous lancez un jeu depuis celui-ci et revient comme il était à la fermeture du jeu. Si vous ramenez RHI vous-même ou le fermez vers la barre système entre-temps, il reste tel que vous l’avez laissé.

### Mode sans échec (sans mods)

Utilisez-le lorsqu’un jeu plante ou a un rendu incorrect et que vous voulez savoir si un mod en est la cause. Ouvrez le menu déroulant à côté de **▶ Lancer** (Tabs et Spotlight) ou faites un clic droit sur le jeu, puis choisissez **Lancer en mode sans échec (sans mods)**.

1. RHI met de côté les fichiers par lesquels ses composants se chargent, en ajoutant `.safemode` à leur nom. Cela couvre ReShade, RenoDX, Luma, les extensions, OptiScaler, DXVK, RE Framework, les Extras et les DLL DLSS / Streamline remplacées.
2. Là où un mod avait remplacé l’un des fichiers propres du jeu, le fichier du jeu retrouve sa place.
3. Le jeu démarre. HDR, résolution, disposition d’affichage et arguments de lancement fonctionnent comme d’habitude.
4. À la fermeture du jeu, tout revient comme avant.

Bon à savoir :

- Une barre au bas de la fenêtre nomme le jeu en mode sans échec. Si le jeu n’a jamais démarré, cliquez sur **Remettre les mods**, ou attendez : RHI le fait de lui-même au bout de cinq minutes.
- Pendant qu’un jeu est en mode sans échec, ses sections sont verrouillées, et Actualiser ainsi que Tout mettre à jour attendent que ses mods soient de retour.
- Si vous fermez RHI pendant que le jeu tourne, les mods reviennent au démarrage suivant de RHI.
- Les mods que vous avez installés vous-même restent actifs. RHI les nomme lorsque le jeu démarre.
- Les paramètres du pilote NVIDIA, les modifications d’`Engine.ini` et les autres éditions de fichiers de configuration ne sont pas annulés.
- Cela ne fonctionne pas pour les jeux situés dans les dossiers protégés `WindowsApps`, car RHI ne peut pas y modifier de fichiers.

## Commutation automatique HDR

Active le HDR de Windows lorsqu’un jeu démarre et le désactive lorsqu’il se ferme.

- **Pour tous les jeux** : Paramètres → Lancement & préréglages → Lorsqu’un jeu démarre → **Windows HDR**. Le ⚙ à côté choisit quels moniteurs basculent ; si aucun n’est coché, seul le moniteur principal le fait.
- **Pour un jeu** : le bouton **HDR** à côté de Lancer (violet = activé). Il prime sur le paramètre global.

RHI mémorise les jeux qu’il a lancés : si vous actualisez ou redémarrez RHI pendant que l’un tourne, HDR et résolution reviennent tout de même à leur état initial quand il se ferme. Si un jeu s’est fermé alors que RHI n’était pas ouvert, RHI les rétablit au démarrage suivant. Avec plusieurs jeux en cours, ils ne reviennent que lorsque le dernier se ferme.

## Commutation automatique de résolution

Bascule vers une résolution cible lorsqu’un jeu démarre et revient en arrière lorsqu’il se ferme.

- **Pour tous les jeux** : Paramètres → Lancement & préréglages → Lorsqu’un jeu démarre → **Changer de résolution** (⚙ pour les moniteurs) et **Résolution**.
- **Pour un jeu** : le bouton **RES** à côté de HDR.

Vous n’utilisez pas ces boutons ? Masquez-les avec **Bouton HDR sur les pages de jeux** et **Bouton Résolution sur les pages de jeux** dans la même carte Paramètres. Le choix propre à un jeu s’applique toujours lorsque vous le lancez.

## Disposition d’affichage au lancement

RHI peut modifier quels écrans sont allumés lorsqu’il lance un jeu, et rétablir votre disposition lorsque le jeu se ferme. Par exemple, Windows ne peut pas activer le HDR lorsque les écrans sont dupliqués ; vous pouvez donc passer de Dupliquer à votre seul écran HDR pour un jeu.

1. Ouvrez Paramètres → Lancement & préréglages → Lorsqu’un jeu démarre → **Disposition d’affichage**.
2. Choisissez **Étendre tous les affichages**, **Dupliquer tous les affichages**, **Un seul affichage**, **Écran principal** (tous les écrans restent allumés et celui que vous choisissez devient l’écran principal de Windows, pour les jeux qui s’ouvrent toujours sur l’écran principal), ou une disposition personnelle. Pour en enregistrer une, configurez Windows comme vous le souhaitez (Win+P ou paramètres d’affichage Windows), puis cliquez sur **Enregistrer la disposition actuelle**.
3. C’est le défaut pour tous les jeux. Un jeu peut avoir son propre choix dans ses paramètres (⚙ à côté de son nom) → Lancement → **Disposition d’affichage au lancement**, et les [modes d’affichage](#modes-daffichage-moniteur--tv) peuvent le définir aussi (par exemple, la TV comme écran principal en mode TV).

La disposition change avant le HDR et la résolution au lancement, et revient après eux. Elle ne s’applique que lorsque vous lancez le jeu depuis RHI.

## Modes d’affichage (moniteur / TV)

Un mode d’affichage est un ensemble enregistré des paramètres que RHI applique à un jeu. Basculez entre eux pour passer un jeu de votre moniteur à votre TV, ou pour essayer différentes configurations. Les modes ne modifient pas votre écran eux-mêmes.

### Configurer

1. Ouvrez Paramètres → Lancement & préréglages → **Modes d’affichage** et réglez **Afficher sur les pages de jeux** sur **Activé**.
2. RHI démarre avec deux modes, **Moniteur** et **TV**. Utilisez **Ajouter un mode** pour en ajouter d’autres (jusqu’à 6) ; le menu **⋯** d’un mode permet de le renommer, déplacer ou supprimer.
3. Cliquez sur **Modifier...** sur un mode et réglez ses valeurs, par exemple DLDSR activé, préréglage DLSS M à 50 % et HDR activé. Un mode n’a besoin que des valeurs qui diffèrent ; tout ce pour quoi il n’a pas de valeur utilise la valeur normale du jeu.

### Utiliser

- Le sélecteur de mode apparaît sur la page de chaque jeu, et dans le menu clic droit du jeu sous **Mode d’affichage**.
- Cliquez sur un mode pour y basculer le jeu. Cliquez à nouveau sur le mode actif (ou choisissez **Désactivé**) pour revenir à vos paramètres globaux.
- **Basculer tous les jeux** (dans la carte Paramètres) met tous les jeux dans un mode en une fois, ou désactive le mode de tous les jeux.
- **Mode personnalisé pour un jeu** : cliquez sur le ⚙ à côté du sélecteur de mode d’un jeu, puis **Créer un mode personnalisé**. Cochez les paramètres qu’il modifie et réglez leurs valeurs.

### Ce qu’un mode peut modifier

- La luminosité maximale, de jeu et d’interface RenoDX, la luminosité maximale RTX HDR et la luminosité maximale NR Nexus (0 pour Auto, ou 400 à 4000 nits).
- Les plafonds d’IPS de ReLimiter, Display Commander et du pilote NVIDIA.
- La génération d’images DLSS (désactivée, 2x à 6x ou dynamique), et les préréglages et échelles de rendu DLSS Super Resolution et Ray Reconstruction.
- Le préréglage ReShade, les touches de superposition et de capture d’écran ReShade, et la touche OSD de ReLimiter.
- Lorsque vous lancez depuis RHI : la disposition d’affichage, Windows HDR, quel écran reçoit le HDR, la résolution et les arguments de lancement.

Les valeurs stockées dans les fichiers du jeu sont écrites dès que vous basculez, elles s’appliquent donc aussi lorsque vous démarrez le jeu depuis Steam. Le mode d’un jeu ne peut pas être changé pendant que le jeu tourne.

### Changer de mode depuis un script

Un script, un raccourci ou un outil qui déplace votre bureau vers la TV peut basculer tous les jeux (ou un jeu) vers un mode sans que vous ouvriez RHI. Le bouton **i** à côté du titre Modes d’affichage contient des lignes PowerShell prêtes à copier avec vos propres noms de modes. Si RHI n’est pas ouvert, il démarre d’abord, et la commande indique si elle a réussi (ajoutez `--quiet` pour exclure sa ligne de résultat de la sortie de votre script). [RHI.Cli](#rhicli-scripts-et-assistants-ia) peut faire la même chose.

## Superposition de RHI

La superposition de RHI est une page RHI plein écran que vous ouvrez par-dessus un jeu, comme la superposition de Steam. Rien n’est installé dans le jeu : c’est une fenêtre propre à RHI, elle fonctionne donc avec n’importe quel jeu et n’importe quelle API graphique. RHI doit être en cours d’exécution (dans la barre système, cela suffit).

### L’activer

Il est désactivé par défaut. Ouvrez Paramètres → **Superposition, Permutation Rapide & Succès** → **Superposition de RHI** et réglez **Superposition de RHI** sur **Activé**. La même carte modifie le raccourci clavier et le raccourci manette.

### Ouvrir et fermer

- **Clavier** : appuyez sur **Alt + `** dans le jeu. Appuyez à nouveau, ou sur **Échap**, pour revenir.
- **Manette** : maintenez **View + Menu** (Share + Options sur PlayStation) pendant une demi-seconde. À l’intérieur : croix directionnelle pour se déplacer, **A** pour sélectionner, **B** pour revenir, **LB / RB** pour sauter d’une colonne à l’autre, stick droit pour défiler.
- Il ne s’ouvre que par-dessus des jeux de votre bibliothèque RHI, et se ferme tout seul si vous faites Alt+Tab ou si le jeu se ferme.
- Il fonctionne dans les jeux sans bordures, fenêtrés et ceux utilisant les optimisations plein écran de Windows. Il ne peut pas s’afficher au-dessus d’un vrai plein écran exclusif ; passez le jeu en sans bordures si rien n’apparaît.
- Pour le désactiver pour un jeu, utilisez [Paramètres du jeu ⚙](#paramètres-du-jeu-) → **Superposition de RHI**.

### Ce qu’il affiche

| Section | Ce qu’elle affiche |
|---|---|
| **Permutation rapide et parties récentes** | Lorsque Permutation Rapide est activé, suspendez le jeu en cours juste à côté de **Revenir au jeu**, passez directement à un jeu suspendu en un clic depuis **Permutation rapide**, ou lancez l’un de vos 5 **Parties récentes** derrière un écran de chargement plein écran avec l’illustration du jeu, pour ne jamais retomber sur le bureau. |
| **Session et temps de jeu** | Depuis combien de temps vous jouez, votre temps de jeu total, si Windows HDR est activé pour le moniteur du jeu (avec sa luminosité maximale), le niveau de **batterie de la manette** et son état de charge (à côté de l’horloge, avec un changement de couleur lorsqu’il est faible) et, sur consoles portables et ordinateurs portables, la batterie du PC. Le temps de jeu total est celui de Steam pour les jeux Steam ; pour les autres jeux, RHI compte le temps pendant lequel le jeu est au premier plan. |
| **Succès** | Vos succès Steam ou Xbox pour le jeu, avec recherche, dates de déblocage et rareté. Les succès verrouillés sont triés des plus obtenus aux moins obtenus. |
| **Captures d’écran** | Les captures d’écran du jeu, les plus récentes en premier. Cliquez sur l’une d’elles pour l’afficher en grand avec **Précédent** / **Suivant**, **Copier**, **Supprimer** (vers la Corbeille), **Ouvrir** et **Afficher dans le dossier**. Les nouvelles captures apparaissent pendant que la page est ouverte. |
| **Ce jeu** | Ce que RHI a installé dans le jeu, avec les versions et les mises à jour en attente, plus ses versions DLSS et Streamline ainsi que les préréglages et l’échelle de rendu dans son profil NVIDIA. |
| **Vos notes** | Vos notes pour le jeu, enregistrées au fur et à mesure de la saisie. |
| **Notes du mod** | Les notes RenoDX et Luma pour le jeu. |
| **Liens** | PCGamingWiki, Nexus Mods et Communauté Steam d’abord, puis les pages de mods du jeu (correctif ultrawide, Ultra+, Discord). |

Sur les écrans larges, il y a trois colonnes (infos du jeu, captures d’écran, succès) ; les fenêtres plus étroites en ont une ou deux.

**Superposition des paramètres Ultra+ (`Alt + U`)** : dans tout jeu utilisant [Ultra+](https://theultraplace.com), appuyez sur **Alt + U** pour faire glisser directement le volet natif **Paramètres d’Ultra+** de RHI sur le côté droit du jeu tout en regardant le jeu s’actualiser en direct à gauche, avec la recherche, le filtrage par catégorie, des indications sur le coût en performances, des préréglages personnalisés et l’annulation en un clic. Il fonctionne même lorsque la Superposition de RHI principale est désactivée (personnalisez le raccourci dans **Paramètres → Superposition et Permutation Rapide**), et est également accessible depuis le bouton **Paramètres d’Ultra+** en haut de la Superposition de RHI.

**Mettre le jeu en pause pendant l’ouverture** (Paramètres, désactivé par défaut, expérimental) : Windows ne peut pas empêcher un jeu de lire la manette en arrière-plan, le jeu réagit donc aussi aux boutons que vous pressez dans la superposition. Cette option fige le jeu jusqu’à ce que vous reveniez. Utilisez-la uniquement avec des jeux solo.

Les **Notes du jeu** peuvent aussi être modifiées dans RHI : clic droit sur un jeu → **Notes du jeu…**.

## Suspension et reprise (Permutation Rapide)

Suspendez un jeu solo en cours d’exécution à 0 % de CPU et de GPU, libérez sa mémoire, et reprenez directement quand vous êtes prêt, jusqu’à **2 jeux suspendus et 1 actif** (3 jeux au total).

> **Idéalement avec la superposition de RHI.** Activez la [superposition de RHI](#superposition-de-rhi) pour la meilleure expérience de reprise rapide : suspendez votre jeu en cours juste à côté de **Revenir au jeu**, passez directement à n’importe quel jeu suspendu en un clic depuis **Permutation rapide**, ou lancez l’un de vos 5 **Parties récentes** derrière un écran de chargement plein écran avec l’illustration du jeu, pour ne jamais retomber sur le bureau.

### L’activer

**Permutation Rapide** est désactivé par défaut.

- **Globalement** : ouvrez Paramètres → **Superposition, Permutation Rapide & Succès** → **Permutation Rapide** et activez **Permutation Rapide**.
- **Par jeu** : activez ou désactivez des jeux individuellement sous le **ReShade ⚙ → Shaders et extensions** de chaque jeu.

Lorsque Permutation Rapide est activé pour un jeu, RHI installe son extension ReShade Permutation Rapide intégrée (`RHI.QuickSwitch.addon64` / `.addon32`, y compris dans `C:\ProgramData\ReShade\` pour les jeux Vulkan). Cela permet aux jeux DirectX 12 de libérer leur VRAM en suspension et de la restaurer à la reprise, aux jeux DirectX 10/11 de libérer de la mémoire GPU, et aux jeux DirectX 9, OpenGL et Vulkan de se mettre en pause proprement.

### Façons de suspendre et de basculer

- **Superposition de RHI** : cliquez sur **Suspendre le jeu** à côté de **Revenir au jeu**, ou choisissez un jeu suspendu dans la carte **Permutation rapide**.
- **Raccourci Permutation Rapide global** : appuyez sur `Ctrl` + votre raccourci de superposition (par défaut `Ctrl + Alt + \``, configurable dans Paramètres → **Superposition, Permutation Rapide & Succès** → **Permutation Rapide**) dans un jeu pour faire défiler directement vos jeux suspendus derrière une transition plein écran fluide avec l’illustration du jeu.
- **Depuis RHI** : utilisez le menu du bouton **Lancer** ou le menu clic droit (**Suspendre** / **Reprendre**). Lancer un nouveau jeu alors qu’un autre tourne propose aussi de suspendre le jeu en cours.
- **RHI.Cli et MCP** : `game suspend` / `game resume` et `rhi_suspend_game` / `rhi_resume_game`.

### Bon à savoir

- **Reprise automatique à la fermeture** : fermer un jeu en cours d’exécution alors qu’un autre est suspendu reprend automatiquement le jeu suspendu au lieu de vous ramener au bureau, et RHI ne vole pas le focus tant qu’un jeu tourne ou est suspendu.
- **Paramètres d’affichage** : suspendre vers le bureau restaure votre disposition d’affichage, le HDR et la résolution ; la reprise les réapplique.
- **Statut Spotlight** : les jeux suspendus affichent un badge ambre **Suspendu** sur leurs couvertures Spotlight avec leur utilisation VRAM en pause.
- **Sûr entre les redémarrages** : les jeux suspendus restent en pause sans risque si vous redémarrez ou mettez à jour RHI, et se rattachent automatiquement à la réouverture de RHI.
- **Uniquement en solo** : n’utilisez pas Permutation Rapide avec des jeux en ligne ou à anti-cheat.

## Enregistrement du gameplay, Rediffusion Instantanée, RHI Pictures et captures HDR

RHI inclut une suite de capture intégrée et sans superflu (`RHI.Capture.exe`) qui remplace **NVIDIA ShadowPlay / NVIDIA App**, **l’Outil Capture d’écran de Windows** et **ShareX** en un seul endroit, avec **aucune injection de DLL dans les jeux** (100 % sans risque vis-à-vis de l’anti-cheat) et un encodage matériel GPU zero-copy sur **NVIDIA (NVENC)**, **AMD (AMF)** et **Intel (QSV)**.

Configurez tout dans **Paramètres → Capture & Rediffusion** :

- **Enregistrement complet du jeu et du bureau (`Alt + F9`) :** enregistrez le gameplay ou l’intégralité de votre bureau en MP4 avec **Auto (HDR10 10 bits)** (HDR10 BT.2020 PQ natif lorsque le HDR de Windows est actif, SDR sinon), **Mappage tonal vers SDR** ou **SDR uniquement**, en **HEVC (H.265)**, **AV1** ou **H.264**, une plage de couleurs **Limitée (standard)** ou **Complète**, un son **AAC 128 kbit/s**, **AAC 192 kbit/s** ou **Sans perte (FLAC)**, en **Stéréo (mixage réduit)** ou **Surround (conserver 5.1 / 7.1)** (5.1 natif en AAC/FLAC et 7.1 natif en FLAC sans perte), une piste audio de microphone séparée en option et une limite **Taille de fichier max.** (préréglages comme 99 Mo pour Discord, ou toute limite **Personnalisée** en Mo).
- **Rediffusion Instantanée (`Alt + F10`), Activer/Désactiver la Rediffusion (`Shift + Alt + F10`) et volet Enregistrement en jeu (`Alt + Z`) :** gardez les 15 s à 5 min précédentes en continu dans la RAM (aucune usure du SSD) et enregistrez des clips à la demande. Activez **Armer la rediffusion uniquement en jeu** pour que RHI arme automatiquement la Rediffusion dès qu’un jeu de votre bibliothèque est en cours d’exécution (y compris les jeux lancés directement depuis Steam, Epic ou le bureau) et laisse votre GPU inactif sur le bureau. Activez ou désactivez la Rediffusion à tout moment avec `Shift + Alt + F10` (avec des signaux sonores distincts pour l’activation et la désactivation), ou appuyez sur **`Alt + Z`** dans n’importe quel jeu pour ouvrir le volet **Enregistrement** à droite. Les raccourcis de capture acceptent également des touches seules (`Print Screen`, `F1–F24`, `Page Up`/`Page Down`, etc.), `Esc` pour supprimer l’affectation et `Backspace` pour revenir à la valeur par défaut.
- **Capture d’écran Instantanée (`Alt + F1`) et RHI Pictures :** appuyez sur `Alt + F1` (ou affectez `Print Screen`) pour prendre un **PNG HDR 16 bits** (ou PNG SDR) de la fenêtre entière ou de l’écran entier, enregistré directement dans `Pictures\RHI Pictures\<Game Name>\` et copié dans votre presse-papiers avec un léger signal sonore.
- **Enregistrement de zone à la ShareX et captures PNG HDR 16 bits figées :** survolez une fenêtre ouverte, un panneau ou un écran et cliquez une fois, ou tracez un cadre personnalisé, sur le bureau ou par-dessus une fenêtre de jeu :
  - **Capturer une image (`Shift + Alt + S`) :** fige instantanément l’écran (afin que les infobulles et les menus restent en place), capture un véritable **PNG HDR 16 bits** (ou PNG SDR) dans `RHI Pictures` et le copie directement dans votre presse-papiers, avec la possibilité de conserver les captures **uniquement dans le presse-papiers** sans les écrire sur le disque.
  - **Enregistrer une zone (`Shift + Alt + F9`) :** enregistre uniquement ce cadre avec un contour discret (exclu de la vidéo), sauvegarde le clip et le copie directement dans votre presse-papiers, avec un léger signal sonore de fin en option.
- **Carte Clips :** parcourez vos enregistrements `.mp4` directement dans la carte **Clips** de Spotlight.

## Captures d’écran

Dans Spotlight, le bouton image à côté du nom du jeu ouvre les captures d’écran du jeu dans le panneau latéral, les plus récentes en premier.

- Cliquez sur une capture d’écran pour l’ouvrir. Faites un clic droit dessus pour la définir comme bannière du jeu, la copier, l’afficher dans son dossier ou la supprimer (vers la Corbeille).
- **Galerie RHI Pictures et ReShade fusionnée :** par défaut, la carte **Captures d’écran** de Spotlight et la galerie de la superposition en jeu fusionnent automatiquement vos captures **RHI Pictures** (`Pictures\RHI Pictures\<Game Name>\`) et **ReShade**, les plus récentes en premier, en utilisant des noms de dossiers par jeu identiques et en s’actualisant immédiatement après chaque capture.
- **Choisissez RHI ou ReShade comme outil de capture d’écran principal :** dans **Paramètres → Capture & Rediffusion**, réglez **Outil de capture d’écran principal** sur **RHI** pour supprimer automatiquement l’affectation de la touche de capture de ReShade (`KeyScreenshot`) dans les jeux non verrouillés et, si vous le souhaitez, déplacer vos captures ReShade existantes dans RHI Pictures. Vous pouvez ainsi affecter `Print Screen` ou n’importe quelle touche à RHI sans captures en double. Activez **Dossiers d’images par jeu** ou choisissez un dossier d’images personnalisé (avec une proposition de déplacement des fichiers) dans la même section.

**Afficher les captures d’écran de Steam, de la NVIDIA App, de la Game Bar ou d’un autre outil**

1. Ouvrez le panneau Captures d’écran du jeu dans Spotlight.
2. Cliquez sur **Choisir un dossier…** et sélectionnez le dossier dans lequel cet outil enregistre les captures de ce jeu.
3. RHI affiche désormais chaque image de ce dossier, ici et dans la superposition de RHI.

Chaque jeu conserve son propre dossier. **Utiliser par défaut** revient au dossier de ReShade. Les captures HDR `.jxr` peuvent ne pas afficher d’aperçu ; utilisez **Ouvrir**.

## Succès

Spotlight et la superposition de RHI peuvent afficher vos succès Steam et Xbox pour le jeu sélectionné. Activez chaque boutique dans Paramètres → **Superposition & Succès** → **Succès** ; les deux sont désactivées par défaut.

- Dans Spotlight, votre progression, votre dernier déblocage et vos déblocages récents s’affichent sous le bouton Lancer. Cliquez dessus pour la liste complète, avec dates de déblocage, rareté et recherche.
- Dans Spotlight, l’épingle dans le coin des succès de la bannière les déplace dans leur propre carte à côté de la page du jeu, toujours visible. L’épingle sur la carte les remet en place.
- **Afficher masqués** à côté de la recherche affiche le nom et la description des succès cachés que vous n’avez pas encore débloqués (ils peuvent révéler l’histoire).
- **Steam** : lus depuis les fichiers de Steam sur votre PC, aucune connexion, clé d’API ni profil public n’est donc nécessaire. Un jeu affiche ses succès dès que vous l’avez lancé sur ce PC.
- **Xbox et Game Pass** : lus depuis les données de l’application Xbox sur votre PC. Si un jeu n’affiche rien, ouvrez sa page une fois dans l’application Xbox.
- **Jeux Xbox plus récents** : l’application Xbox ne conserve plus leurs succès sur votre PC. Ajoutez votre propre **clé d’API OpenXBL** gratuite (sous le commutateur Xbox dans Paramètres → Superposition & Succès → Succès ; **Obtenir une clé d’API gratuite** ouvre xbl.io, où vous vous connectez avec votre compte Xbox et copiez votre clé ; collez-la et cliquez sur **Enregistrer**) et RHI lit plutôt vos succès depuis votre compte Xbox, avec dates de déblocage, rareté et Gamerscore. Gardez la clé pour vous.

## Barre système et jump list

Paramètres → Général → **Windows et mode administrateur** :

- **Fermer vers la barre système** : fermer la fenêtre cache RHI dans la barre système. Double-cliquez sur l’icône de la barre système pour la rouvrir.
- **Jeux récents dans le menu de la barre système** : vos cinq derniers jeux lancés dans le menu de la barre système et la jump list de la barre des tâches.
- **Démarrer avec Windows** : démarre RHI minimisé dans la barre système lorsque vous ouvrez votre session. Fonctionne avec le Mode Administrateur.

Relancer RHI alors qu’il est déjà en cours d’exécution ramène la fenêtre existante au premier plan.

---

# Partie 10 : La page Paramètres

La page Paramètres est une page unique à défilement comportant dix sections : Général, Comptes & Données, ReShade, RenoDX & Luma, Affichage, Lancement & préréglages, Paramètres DLSS / Streamline, Paramètres du pilote, Composants, Superposition, Permutation Rapide & Succès, et Outils & Maintenance.

- **Rechercher un paramètre (`Ctrl + F` / `Ctrl + K`)**, en haut de la barre latérale, cherche dans chaque libellé, description et infobulle des 16 pages (y compris les cartes repliées). Cliquez sur un résultat pour accéder directement à la page, déplier la carte et mettre en surbrillance le paramètre exact.
- **Barre latérale groupée :** les Paramètres sont organisés en **Paramètres rapides** (page d’accueil avec vos commutateurs les plus utilisés et des tuiles d’accès rapide) et 5 groupes clairs (**Application**, **Jeu**, **Affichage & GPU**, **Mods** et **Système**), chacun ouvrant une page ciblée sur une seule catégorie (dont une page dédiée **Capture & Rediffusion**). Sur les fenêtres étroites, la barre latérale devient automatiquement un menu déroulant compact de catégories en haut.
- **Cartes repliables :** sur les pages à plusieurs cartes, cliquez sur l’en-tête d’une carte (`▾` / `▸`) pour la replier ou la déplier.
- Chaque carte a une courte description ; les explications plus longues sont derrière son lien **Plus** (la recherche des Paramètres les trouve tout de même).
- Les listes (modes d’affichage, préréglages Optimiser, compilations OptiScaler personnalisées) disposent de **Modifier...** et d’un menu **⋯** pour renommer, déplacer, masquer, supprimer ou remplacer une entrée.

## Général

**Mises à jour**

| Paramètre | Fonction |
|---|---|
| **Vérifier les mises à jour** | Vérifie immédiatement chaque composant et l’application. Le panneau au-dessus indique quand la prochaine vérification automatique s’exécute et quand la dernière a eu lieu. |
| **Vérifications en arrière-plan** | **Activées** (par défaut) : vérifie après le démarrage, puis toutes les heures avec un [jeton GitHub](#ajouter-un-jeton-github-recommandé), ou toutes les 4 heures sans. **Minimal** : actualise uniquement les données de RHI automatiquement ; les composants sont vérifiés lorsque vous cliquez sur Actualiser, Tout mettre à jour ou Vérifier les mises à jour. |
| **Obtenir les mises à jour bêta** | Désactivé par défaut. Permet d’obtenir en avance les compilations de test de la prochaine version. Vous passez sur la version complète à sa sortie, et le désactiver ne vous fait jamais revenir à une version antérieure. Tant que vous êtes sur une bêta, **Retour à la version stable** en dessous télécharge et installe la dernière version stable. |
| **Composants à vérifier** | **Choisir** sélectionne les composants couverts par Tout mettre à jour et les vérifications de mises à jour pour tous les jeux : ReShade, RenoDX, ReLimiter, Display Commander, OptiScaler, RE Framework, DXVK, Luma. |
| **Mises à jour automatiques → Composants** | Désactivé par défaut. Activé : les mises à jour de composants sont installées en arrière-plan. Les jeux en cours d’exécution sont mis à jour après leur fermeture. |

Les propres mises à jour de RHI ne sont jamais installées sans demander.

### Windows et mode administrateur

| Paramètre | Fonction |
|---|---|
| **Fermer vers la barre système**, **Jeux récents dans le menu de la barre système**, **Démarrer avec Windows** | Voir [Barre système et jump list](#barre-système-et-jump-list). |
| **Mode Administrateur** | RHI démarre en tant qu’administrateur sans demande à chaque fois (via une tâche planifiée appelée « RHI Admin Mode »). Nécessaire pour les Paramètres du pilote par jeu, ReBAR, l’indicateur DLSS, DLDSR et le redémarrage du pilote (RTX HDR et les indicateurs RTX Video demandent les droits administrateur à chaque fois sans lui). L’activer ou le désactiver demande la permission une fois et prend effet après le redémarrage de RHI. Si le Mode Administrateur ne fonctionnait pas sur batterie (consoles portables et ordinateurs portables) avant la 2.9.6.6, désactivez-le et réactivez-le pour corriger le problème. |
| **RHI.Cli (scripts et agents)** | Désactivé par défaut. Permet à [RHI.Cli](#rhicli-scripts-et-assistants-ia) et aux assistants IA de contrôler RHI. |
| **Drop Helper** | Activé par défaut ; utilisé uniquement en Mode Administrateur. Permet de glisser des fichiers depuis Discord et les navigateurs sur RHI lorsqu’il tourne en tant qu’administrateur. Nécessite un redémarrage pour prendre effet. |
| **Prise en charge des manettes** | Activée par défaut. Voir [Prise en charge des manettes](#prise-en-charge-des-manettes). |

**Langue et apparence** : langue, thème de couleur, thèmes enregistrés et tailles. Voir [Langue](#langue) et [Couleurs et tailles](#couleurs-et-tailles).

## Comptes & Données

- **Jeton GitHub** : voir [Ajouter un jeton GitHub](#ajouter-un-jeton-github-recommandé).
- **Source des données de mods** : **Base de données RHI** (par défaut) ou **Wiki RenoDX**. Le changer actualise la bibliothèque.
- **Nexus Mods** : **Ajouter une clé** demande votre clé d’API personnelle (en bas de votre page Nexus Mods API Keys ; le lien est dans la boîte de dialogue). Le statut affiche votre nom et si le compte est Premium ou Gratuit. Avec une clé, les comptes Premium téléchargent les mods RenoDX et Luma depuis Nexus Mods dans RHI, et les comptes gratuits vont directement à la page de téléchargement du fichier. **Déconnecter** retire la clé. Voir [RenoDX](#comment-un-jeu-obtient-son-mod) et [Luma Framework](#luma-framework).
- **Illustrations** : **Utiliser les illustrations de ma bibliothèque Steam**, **Compléter les illustrations manquantes depuis SteamGridDB** et votre **Clé d’API SteamGridDB** (avec un lien pour en obtenir une gratuite). Voir [Illustrations](#illustrations).

## ReShade, RenoDX & Luma

Défauts pour tous les jeux utilisant ReShade. Chaque jeu peut toujours les modifier dans son propre ReShade ⚙.

- **Touches, captures d’écran et luminosité** : voir [Paramètres pour tous les jeux](#paramètres-pour-tous-les-jeux).
- **Shaders et extensions** : **Shaders** (voir [Packs de shaders](#choisir-les-shaders-de-chaque-jeu)), **Télécharger tous les shaders** et **Dossier de surveillance des extensions** (voir [Dossier de surveillance des extensions](#dossier-de-surveillance-des-extensions)).

## Affichage

**Moniteurs** : chaque moniteur connecté, avec sa **Résolution**, son **Taux de rafraîchissement**, son commutateur **HDR** et son **Profil de couleur** (comme Paramètres Windows › Système › Écran › Profil de couleur : profils HDR lorsque le HDR est activé, y compris ceux créés par Windows HDR Calibration, profils SDR lorsqu’il est désactivé). Les modifications s’appliquent immédiatement. Après un changement de résolution ou de taux de rafraîchissement, cliquez sur **Conserver** dans les 15 secondes sinon il revient de lui-même, afin qu’un moniteur qui devient noir se rétablisse tout seul. **Windows HDR Calibration** ouvre l’application de Microsoft (ou sa page Microsoft Store), et **Étalonnage des couleurs de l’écran** ouvre l’étalonnage SDR de Windows.

- **Commandes HDR du bureau Windows** (pour chaque moniteur HDR, sous **Moniteurs**) :
  - **Renforcement EOTF du bureau (expérimental)** : éclaircit un bureau HDR terne avec une courbe fixe et une **Atténuation des hautes lumières** facultative près de la luminosité maximale. Se met automatiquement en pause pour les jeux détectés (y compris les jeux SDR) et restaure votre profil d’origine à la fermeture. Nécessite un profil Windows HDR Calibration compatible, propre à l’utilisateur.
  - **Correction gamma SDR (expérimental)** : redonne de la profondeur aux ombres SDR délavées dans Windows HDR (gamma 2.2 ou 2.4, avec un réglage du **Niveau des noirs**). Se met par défaut en pause pour les jeux HDR détectés (modifiable pour chaque jeu dans les **Paramètres du jeu**) et restaure votre étalonnage d’origine à la fermeture. Nécessite un profil Windows HDR Calibration compatible, propre à l’utilisateur.
  - **Blanc de référence SDR (nits)** : définit la luminosité du blanc SDR directement en nits (80 à 480 nits, aucun profil d’étalonnage nécessaire) au lieu de suivre le curseur de Windows. La fermeture de RHI restaure le niveau précédent ; déplacer le curseur de Windows rend la main à Windows.
  - Ces trois réglages sont aussi contrôlables depuis `RHI.Cli` / MCP (`monitor gamma`).

**Couleur** (écrans NVIDIA), côte à côte :

- **Couleur de sortie** : choisissez un moniteur, réglez **Profondeur de couleur** (8, 10 ou 12 bpc) et **Plage dynamique** (Complète ou Limitée), puis cliquez sur **Appliquer**.
- **Éclat numérique** (**Ajuster**) : saturation par moniteur, réappliquée à chaque démarrage de RHI.

**DLDSR** : basculez entre configurations DLDSR NVIDIA sans ouvrir le Panneau de configuration NVIDIA. Nécessite le Mode Administrateur. L’état actuel est à gauche et vos états enregistrés à droite.

1. Dans le Panneau de configuration NVIDIA, définissez les facteurs DSR voulus (Gérer les paramètres 3D → DSR – Facteurs).
2. Dans RHI, cliquez sur **Capturer l’état actuel** et nommez l’état (par exemple « 2.25x uniquement »).
3. Répétez pour chaque configuration voulue, y compris une avec DLDSR désactivé.
4. Plus tard, choisissez un état sous **État enregistré** et cliquez sur **Appliquer**. **Lissage** possède son propre curseur et son bouton **Définir**.

L’application redémarre le pilote graphique : l’écran devient noir pendant environ 15 secondes, et les overclocks et undervolts GPU (MSI Afterburner, réglage de la NVIDIA App) sont réinitialisés ; réappliquez-les ensuite. Le bouton **i** contient une aide étape par étape.

**RTX Video** : RTX Video Super Resolution et RTX Video HDR, pour les vidéos dans les navigateurs et lecteurs vidéo (pas les jeux). Nécessite une carte RTX. Affiche en direct si chacun est actif sur une vidéo. Sans la NVIDIA App, vous disposez de Super Resolution, HDR activé/désactivé et des indicateurs de statut (changer un indicateur nécessite alors les droits administrateur et un redémarrage du pilote graphique, et les navigateurs doivent être rouverts ensuite) ; sur les pilotes allégés ou NVCleanstall sans NVIDIA App ni Panneau de configuration, RHI enregistre les paramètres directement dans le registre du pilote au moyen d’un bouton **Appliquer**, avec un redémarrage facultatif du pilote graphique. La priorité GPU et les curseurs HDR nécessitent la NVIDIA App.

- **Super Resolution** : Désactivée, Auto ou une qualité fixe.
- **HDR** : activé ou désactivé, avec luminosité maximale, gris moyen, contraste et saturation. Nécessite Windows HDR activé.

## Lancement & préréglages

Ce que fait RHI lorsqu’il lance un jeu.

- **Lorsqu’un jeu démarre** : **Windows HDR**, **Changer de résolution** et la **Résolution** cible (voir [Commutation automatique HDR](#commutation-automatique-hdr)), **Minimiser pendant qu’un jeu tourne** (voir [Lancer les jeux](#lancer-les-jeux)), **Disposition d’affichage** (voir [Disposition d’affichage au lancement](#disposition-daffichage-au-lancement)), et les deux options qui masquent les boutons HDR et Résolution sur les pages de jeux.
- **Modes d’affichage** : voir [Modes d’affichage](#modes-daffichage-moniteur--tv).
- **Préréglages Optimiser** : voir [Préréglages Optimiser](#préréglages-optimiser).

## Paramètres DLSS / Streamline

- **Défauts → Configurer les défauts** : votre version, préréglage et échelle de rendu préférés pour Super Resolution, Ray Reconstruction, Génération d’images et Rendu Neural, plus la version de Streamline. Laissez une colonne sur **Par défaut** pour ne pas la modifier. Utilisé par Application rapide et Déploiement par lot.
- **Mises à jour et options** : **Mises à jour automatiques** pour **DLSS** et **Streamline** (Désactivées par défaut). Lorsqu’une nouvelle version sort, les jeux qui étaient sur l’avant-dernière version la plus récente passent à la nouvelle ; les jeux où vous avez choisi une version plus ancienne restent intacts.
- **Indicateur DLSS** : affiche les informations DLSS dans les jeux. Nécessite le Mode Administrateur.
- **Génération multi-images (RTX 50)** : **Images max.** et **IPS cible** par défaut pour la Génération dynamique multi-images.
- **Déploiement par lot** : appliquez des versions et préréglages à plusieurs jeux en une fois.
  1. Cliquez sur **Déploiement par lot** et cochez les jeux.
  2. Choisissez les versions et préréglages.
  3. Cliquez sur **Déployer**. Les jeux déjà sur la version choisie sont ignorés. **Restaurer** remet les originaux pour les jeux cochés.

## Paramètres du pilote (pour tous les jeux)

Défauts du pilote NVIDIA pour tous les jeux. La section [Paramètres du pilote](#paramètres-du-pilote) propre à un jeu prime sur ceux-ci.

**Mises à jour du pilote** : le pilote installé et le plus récent, **Vérifier maintenant**, Game Ready ou Studio, et la façon dont les pilotes sont installés. Voir [Mises à jour du pilote NVIDIA](#mises-à-jour-du-pilote-nvidia).

**Défauts du pilote**

- **SynchroV**, **Limite d’IPS** (Désactivée, un plafond VRR ou Personnalisée ; les jeux avec ReLimiter ou Display Commander sont réglés sur Désactivée afin que les limiteurs ne se concurrencent pas), **Taux de rafraîchissement préféré** et **Mode d’alimentation**.
- **G-Sync**, **Mode G-Sync** (Désactivé, Plein écran uniquement, Plein écran/Fenêtré) et l’**Indicateur G-Sync**.
- **G-SYNC sur chaque moniteur** (le ⚙ à côté de G-Sync) : le même commutateur que dans la NVIDIA App, dont les moniteurs G-SYNC Compatible que NVIDIA n’a pas validés ont besoin pour que G-SYNC y fonctionne.
  1. Cliquez sur le ⚙ et réglez chaque moniteur sur **Autorisé** ou **Désactivé**.
  2. Redémarrez Windows, ou cliquez sur **Redémarrer le pilote maintenant** (nécessite le Mode Administrateur ; les écrans deviennent noirs pendant quelques secondes, et les overclocks GPU sont réinitialisés).
- **Taille du cache de shaders** (de 512 Mo à Illimitée ; par défaut 16 Go) et **Précompilation des shaders**.
- **Compiler les shaders maintenant** : lance le compilateur de shaders de NVIDIA immédiatement au lieu d’attendre que votre PC soit inactif, afin que les jeux saccadent moins la première fois que vous y jouez après une mise à jour du pilote. Cela affiche la progression, prend quelques minutes, et le même bouton l’arrête.
- **ReBAR** et **Limite de taille ReBAR** (nécessitent le Mode Administrateur).

**Profils**

- **Créer les profils manquants** : crée des profils NVIDIA pour les jeux de la bibliothèque qui n’en ont pas, afin que les paramètres globaux s’y appliquent.
- **Sauvegarder les profils** / **Restaurer les profils** : enregistre et restaure les paramètres NVIDIA des jeux de votre bibliothèque (paramètres du pilote, préréglages DLSS, échelles de rendu, MFG, RTX HDR), par exemple après une réinstallation du pilote.
- **Supprimer les limites de remplacement de la NVIDIA App...** : empêche la NVIDIA App de réinitialiser les préréglages et versions DLSS sur les jeux qu’elle ne prend pas en charge. Relancez-le après une mise à jour du pilote ou de la NVIDIA App.
- **Réinitialiser tous les profils de jeux** supprime chaque remplacement par jeu et réinitialise les paramètres globaux. **Vider le cache de shaders** supprime les caches de shaders de NVIDIA. Les deux demandent d’abord confirmation et sont irréversibles.

## Composants

Défauts pour chaque composant. Le ⚙ de chaque jeu prime sur ceux-ci.

- **ReLimiter** : voir [ReLimiter](#relimiter). Également **Limite d’IPS du pilote à l’installation** : **Désactiver** (par défaut) règle la limite d’IPS NVIDIA d’un jeu sur Désactivée lorsque vous installez ReLimiter ou Display Commander ; **Ne pas toucher** conserve la limite propre à chaque jeu lorsque vous les installez ou les retirez et lorsque vous choisissez une limite d’IPS globale.
- **OptiScaler** : voir [Avant votre première installation](#avant-votre-première-installation), avec **Compilations OptiScaler personnalisées** en dessous (voir [Compilations OptiScaler personnalisées](#compilations-optiscaler-personnalisées)).
- **Touches GITC Uplift et HSF** (une seule carte) : la **Touche marche/arrêt NR** d’Uplift avec **Écrire la touche dans tous les jeux Uplift**, et les touches en jeu de HSF (y compris **Coin de la superposition**) avec **Écrire les touches dans tous les jeux HSF**.

## Superposition, Permutation Rapide & Succès

- **Superposition de RHI** : **Superposition de RHI** (désactivé par défaut), **Manette (maintenir View + Menu)**, **Raccourci** (cliquez sur le champ et appuyez sur une touche avec Ctrl ou Alt ; Retour arrière remet Alt + `) et **Mettre le jeu en pause pendant l’ouverture**. La ligne sous la carte indique lorsqu’un autre programme utilise déjà la touche. Voir [Superposition de RHI](#superposition-de-rhi).
- **Permutation Rapide** : **Permutation Rapide** (désactivé par défaut, jusqu’à 2 jeux suspendus / 3 jeux au total ; activation/désactivation par jeu sous le ReShade ⚙ de chaque jeu) et **Raccourci Permutation Rapide** (par défaut `Ctrl + Alt + \``). Voir [Suspension et reprise (Permutation Rapide)](#suspension-et-reprise-permutation-rapide).
- **Succès** : **Steam** et **Xbox**, tous deux désactivés par défaut, et une **clé d’API OpenXBL** optionnelle sous le commutateur Xbox pour les jeux Xbox plus récents. Voir [Succès](#succès).

## Outils & Maintenance

- **Bibliothèque de jeux** : vos [dossiers de jeux personnalisés](#dossiers-de-jeux-personnalisés), et **Jeux retirés** avec **Restaurer** pour chacun.
- **ZeroHook** : la version installée, **Afficher dans la barre supérieure**, **Mises à jour automatiques**, **Ouvrir**, **Mettre à jour maintenant**, **Page GitHub** et **Retirer**. Voir [ZeroHook](#zerohook-starlit-observatory-et-ultra-mod-manager).
- **Starlit Observatory** : la version installée, **Afficher dans la barre supérieure**, **Mises à jour automatiques**, **Ouvrir**, **Mettre à jour maintenant**, **Page GitHub** et **Retirer**. Voir [Starlit Observatory](#zerohook-starlit-observatory-et-ultra-mod-manager).
- **Emplacement des données** : déplace les données de RHI entre AppData et le dossier d’installation de RHI. Voir [Emplacement des données](#emplacement-des-données).
- **DLL personnalisées** : ouvre votre dossier de DLL personnalisées. Voir [DLL personnalisées](#dll-personnalisées).
- **Sauvegarde et restauration** : voir [Sauvegarde et restauration](#sauvegarde-et-restauration).
- **Déployer vers plusieurs jeux** : déployez `ReShade.ini`, `relimiter.ini`, `DisplayCommander.ini` ou `OptiScaler.ini` vers plusieurs jeux à la fois, ou un **Préréglage ReShade**.
- **Dossiers et journaux** : **Données RHI**, **Téléchargements**, **Personnalisé**, **Journaux**, **Copier les journaux** (compresse vos journaux en zip et les copie dans le presse-papiers pour les coller sur Discord ; les journaux et rapports de plantage masquent votre nom d’utilisateur Windows et vos identifiants de compte) et **Exporter les données de jeux** (compresse en zip les données de détection de votre bibliothèque pour le partage).
- **Dépannage** :
  - **Actualisation complète** : vide les caches de RHI et rescanne tout depuis zéro. Utilisez-le lorsque quelque chose semble obsolète. Si cela ne concerne qu’un seul jeu, [actualisez uniquement celui-ci](#actualiser-complètement-un-jeu) à la place.
  - **Purger les fichiers de staging** : supprime les téléchargements mis en cache pour libérer de l’espace. Ils se retéléchargent lorsque nécessaire.

---

# Partie 11 : Mises à jour, sauvegardes et maintenance

## Tout mettre à jour

**Tout mettre à jour** dans la barre supérieure met à jour les composants installés dans toute votre bibliothèque, dans cet ordre : ReShade, RenoDX, ReLimiter, Display Commander, OptiScaler, RE Framework, DXVK, Luma et DOF Fix.

**Voir ce qu’il va faire** : survolez le bouton pour voir chaque jeu et ses mises à jour. Si certaines mises à jour ne peuvent pas être installées, RHI les liste à la fin avec la raison lorsqu’il la connaît.

**Laisser quelque chose de côté**

- Pour tous les jeux : Paramètres → Général → **Composants à vérifier** → **Choisir**. RHI arrête alors aussi de vérifier ce composant, et les mises à jour automatiques le laissent tranquille.
- Pour un jeu : le ⚙ du composant → **Tout mettre à jour** → **Exclure**.

**Toujours ignorés** : jeux masqués, ReShade Ancien et Personnalisé, une version ReLimiter que vous avez choisie, compilations et versions d’OptiScaler épinglées, compilations OptiScaler personnalisées, et fichiers qui appartiennent à un autre outil.

Bon à savoir :

- ReShade est réinstallé dans chaque jeu ReShade. Les autres composants ne sont mis à jour que là où il y a une mise à jour.
- Les jeux Vulkan partagent un seul ReShade ; si un jeu Vulkan est exclu, la copie partagée n’est pas mise à jour.

## Vérifications automatiques et en arrière-plan

- Avec **Vérifications en arrière-plan** activées, RHI vérifie quelques minutes après le démarrage puis toutes les heures avec un jeton GitHub (toutes les 4 heures sans).
- Les packs de shaders, extensions, et les outils Extras et Expérimental (HSF, GITC Uplift, les débloqueurs MFG, RTX Encore, BFI Presenter, HDR Bridge, Unity Upscaler Bridge, URTI, CRCGI, FrameWarp, Reflex2Warp) ne font pas partie de Tout mettre à jour. RHI télécharge leurs nouvelles versions au démarrage et à chaque vérification, et les place dans vos jeux lorsque **Mises à jour automatiques → Composants** est activé. S’il est désactivé, RHI ne modifie pas les fichiers de vos jeux de lui-même.
- Avec **Mises à jour automatiques → Composants** activé, les mises à jour de composants sont installées sans demander. Les jeux qui tournent sont mis à jour après leur fermeture.
- Chaque mise à jour de composant est listée dans la fenêtre **Mises à jour** (barre d’état, ou Aide → Journal des mises à jour).

### Lorsqu’un auteur retire une publication

Parfois un auteur retire une publication (par exemple en la transformant en préversion). RHI ne revient jamais de lui-même à une version plus ancienne : il conserve celle que vous avez et l’indique dans la barre d’état. **Mises à jour des composants** (Mises à jour, en bas à droite) liste la publication retirée avec deux boutons : **Revenir** à la dernière version de l’auteur, ou **Conserver** celle que vous avez.

DXVK et Universal MFG Unlocker ne se téléchargent que lorsqu’un jeu les utilise ou que vous les installez, car les programmes antivirus les signalent souvent comme faux positifs. Si un antivirus supprime un fichier juste après que RHI l’a téléchargé, RHI vous le dit et explique comment ajouter une exclusion.

## Mises à jour de l’application

RHI vérifie la disponibilité d’une nouvelle version au démarrage, à chaque vérification en arrière-plan, lorsque vous cliquez sur **Vérifier les mises à jour**, et lorsque vous cliquez sur le numéro de version.

1. Lorsqu’une mise à jour est trouvée, cliquez sur **Mettre à jour maintenant** (ou **Plus tard**).
2. RHI la télécharge et vérifie qu’il s’agit exactement du fichier publié sur GitHub (SHA-256). Si ce n’est pas le cas, ou si cela ne peut pas être vérifié, rien n’est installé et RHI vous dit pourquoi.
3. Une petite fenêtre de progression s’affiche pendant l’installation. Windows demande la permission sauf si le Mode Administrateur est activé.
4. RHI se rouvre et affiche Quoi de neuf. Votre dossier d’installation et vos raccourcis restent tels quels.

**Mises à jour bêta** : activez **Obtenir les mises à jour bêta** dans Paramètres → Général → Mises à jour pour obtenir les compilations de test en avance. **Retour à la version stable** (affiché tant que vous êtes sur une bêta) installe la dernière version stable.

## Limite de débit GitHub

Sans jeton, GitHub autorise 60 requêtes par heure. Lorsque ce quota est atteint, les téléchargements et vérifications échouent pour le reste de l’heure. RHI économise les requêtes en se souvenant de ce qu’il a déjà vérifié, mais ajouter un [jeton GitHub](#ajouter-un-jeton-github-recommandé) est la solution.

## Sauvegarde et restauration

Vous reformatez ou passez à un nouveau PC ? RHI peut tout emmener avec lui.

### Configurer les sauvegardes

1. Ouvrez Paramètres → Outils & Maintenance → **Sauvegarde et restauration**.
2. Cliquez sur **Choisir un dossier...** et choisissez un dossier qui survit à un reformatage : un autre lecteur, OneDrive ou une clé USB.
3. Réglez **Sauvegardes automatiques** sur **Activé**. RHI sauvegarde alors au plus une fois par jour, uniquement lorsque quelque chose a changé, et conserve les 5 plus récentes. **Sauvegarder maintenant** en crée une immédiatement ; RHI ne supprime jamais les sauvegardes que vous créez vous-même.

### Restaurer

1. Sur une installation fraîche, cliquez sur **Choisir une sauvegarde...** dans la fenêtre de bienvenue. Sur une installation existante, utilisez **Restaurer depuis une sauvegarde...** dans la même carte Paramètres.
2. RHI redémarre et scanne vos jeux.
3. Une liste **Restaurer vos jeux** montre ce qui était installé dans chaque jeu, tout coché. Décochez ce que vous ne voulez pas, puis cliquez sur **Restaurer**. RHI réinstalle le tout avec vos paramètres.

### Ce qu’il y a dans une sauvegarde

| Inclus | Non inclus |
|---|---|
| Les paramètres de RHI et chaque choix par jeu | Votre jeton GitHub et vos clés d’API |
| Vos préréglages, fichiers ini enregistrés, compilations personnalisées, shaders et extensions personnalisés, et illustrations personnalisées | Les téléchargements que RHI peut récupérer à nouveau |
| Quels composants étaient installés dans chaque jeu : ReShade, DXVK, RE Framework, RenoDX, Luma, ReLimiter, Display Commander, DOF Fix, OptiScaler | Les Extras comme HSF, RTX Encore et les débloqueurs MFG, et les échanges DLSS / Streamline : configurez-les à nouveau depuis la page de chaque jeu (leurs paramètres sont conservés) |
| Les fichiers de paramètres de chaque jeu (ReShade, ReLimiter, Display Commander, OptiScaler, HSF, DXVK) et son préréglage ReShade | |
| Vos paramètres de pilote NVIDIA | |
| Notes de jeux, temps de jeu, activité de jeu et collections | L’historique des **Changements récents** |

Les paramètres remplacés par une restauration sont conservés dans `%LOCALAPPDATA%\RHI\Backups\`.

## Où sont passés les Game Overrides

La section **Game Overrides** a été retirée dans RHI 2.9.6.3. Chaque paramètre qu’elle avait se trouve maintenant dans l’un de ces endroits :

| Paramètre | Où il se trouve |
|---|---|
| Nom du jeu, Bitness, API graphique, Exécutable de lancement et arguments, Réinitialiser | [Paramètres du jeu ⚙](#paramètres-du-jeu-) |
| Nom du mod Wiki, Recherche Wiki | RenoDX ⚙ → **Correspondance de mod** |
| Canal ReShade, Nom de la DLL ReShade, Shaders, Extensions, Sélectionner un préréglage ReShade | [ReShade ⚙](#reshade-) |
| Noms de DLL Display Commander et OptiScaler | Leur propre ⚙ |
| Inclusion dans les mises à jour | La ligne **Tout mettre à jour** dans le ⚙ de chaque composant |

## Gestion

| Bouton | Fonction |
|---|---|
| **Retirer de RHI** | Retire le jeu de toutes les listes. Voir [Retirer un jeu de RHI](#retirer-un-jeu-de-rhi). |
| **Copier le rapport** | Construit un rapport de l’état de détection et d’installation de ce jeu pour les rapports de bugs. RHI vous demande d’abord de corriger toute valeur incorrecte, vous laisse ajouter une description, puis copie le rapport dans le presse-papiers. |

**Dossier d’installation** (Changer et Réinitialiser) se trouve dans les paramètres du jeu (⚙ à côté de son nom) → Lancement. Voir [Quand un jeu est déplacé](#quand-un-jeu-est-déplacé).

---

# Partie 12 : Autres façons d’installer

## Glisser-déposer

Déposez n’importe lequel de ceux-ci sur la fenêtre RHI :

| Vous déposez | RHI fait |
|---|---|
| Un `.exe` de jeu | Demande un nom et ajoute le jeu |
| `.addon64` / `.addon32` / `.addon` | Demande quel jeu, confirme, puis l’installe. Les extensions Luma passent par l’installation Luma |
| Un `.zip` / `.7z` Luma | Installe le mod Luma |
| Le zip d’une compilation HSF | Demande quel jeu et l’installe en tant que compilation de test |
| Une archive contenant un `OptiScaler.dll` | Propose de l’ajouter en tant que compilation OptiScaler personnalisée |
| Une autre archive (`.zip`, `.7z`, `.rar`, `.tar`, `.gz` et plus) | L’extrait et installe les extensions RenoDX ou Luma à l’intérieur |
| Un préréglage ReShade `.ini` | L’enregistre, le déploie vers un jeu et propose d’installer ses shaders |
| Un lien depuis un navigateur ou Discord | Télécharge l’extension ou l’archive vers lequel il pointe, puis gère le fichier. RHI indique qu’il télécharge, et dit pourquoi s’il échoue (par exemple un lien Discord expiré) |

Lorsque RHI tourne en tant qu’administrateur, Windows bloque les dépôts depuis des applications comme Discord ; le paramètre **Drop Helper** contourne cela.

## Dossier de surveillance des extensions

RHI surveille un dossier (votre dossier **Téléchargements** par défaut ; changez-le dans Paramètres → ReShade, RenoDX & Luma → Shaders et extensions) pour de nouvelles extensions RenoDX (`renodx-*.addon64` / `.addon32`) et archives avec « renodx » ou « luma » dans le nom, et propose de les installer. Les fichiers d’extensions et les archives Luma sont supprimés après une installation réussie ; les autres archives sont laissées où elles sont.

Double-cliquer sur un fichier `renodx-*.addon64` ou `.addon32` dans l’Explorateur l’ouvre dans RHI et démarre l’installation.

## Jeux Vulkan

Les jeux Vulkan utilisent la couche Vulkan de ReShade, installée une fois dans `C:\ProgramData\ReShade\` (cela nécessite la permission administrateur ; RHI la demande). Ensuite, chaque jeu Vulkan reçoit son propre `reshade.ini` et ses shaders, et son statut affiche **(Vulkan)**.

- Tous les jeux Vulkan partagent la même couche, donc changer le canal ReShade sur un jeu Vulkan s’applique à tous, après confirmation.
- Les jeux Vulkan indiquent lorsqu’une mise à jour ReShade est disponible, et Tout mettre à jour les met à jour.
- Pour les jeux qui prennent en charge à la fois DirectX et Vulkan, réglez **API graphique** dans les [Paramètres du jeu ⚙](#paramètres-du-jeu-) sur celle avec laquelle vous jouez.

## Ryubing (émulateur Nintendo Switch)

Glissez `Ryujinx.exe` sur la fenêtre pour ajouter Ryubing. Il est traité comme un jeu Vulkan. Installer RenoDX dessus installe les extensions RenoDX pour tous les jeux Switch pris en charge en une fois (affiché comme « Ryubing (9 jeux) »).

## Liens : Nexus, PCGamingWiki, UW Fix, Ultra+

Boutons dans l’en-tête du jeu, affichés lorsqu’une page existe :

- **Nexus Mods** : la page Nexus Mods du jeu.
- **PCGamingWiki** : la page du jeu. Les données PCGamingWiki de RHI remplissent aussi les informations de moteur, d’API et de dossier de configuration lorsqu’il ne peut pas les détecter.
- **Correctif d'écran ultra-large** : un correctif de Lyall, RoseTheFlower ou p1xel8ted.
- **Ultra+** : la page du jeu sur The Ultra Place.

Recherchez `UW Fix` ou `Ultra+` pour lister les jeux qui en ont un.

## ZeroHook, Starlit Observatory et Ultra+ Mod Manager

Trois outils séparés qui fonctionnent sur tout votre PC plutôt que sur un seul jeu. Tous les trois sont dans la barre supérieure.

**[ZeroHook](https://github.com/GS-ZeroHook/ZeroHook)** par GS bloque les hooks de superposition (Steam, Discord, capture NVIDIA et AMD, RTSS et autres) et les processus superflus en arrière-plan sur le système, et montre quelles DLL sont chargées dans un jeu en cours d’exécution.

- Cliquez sur **ZeroHook** dans la barre supérieure. La première fois, RHI présente ce qu’il fait, puis télécharge le `ZeroHook.exe` officiel depuis GitHub (vérifié par taille et SHA-256) et l’ouvre.
- ZeroHook se met à jour lui-même. Pour que RHI le mette aussi à jour, activez **Mises à jour automatiques** dans Paramètres → Outils & Maintenance → **ZeroHook**, qui dispose aussi de **Afficher dans la barre supérieure**, **Ouvrir**, **Mettre à jour maintenant**, **Page GitHub** et **Retirer**.
- Ses changements s’appliquent à tous les jeux et se défont avec les boutons **Restaurer** de ZeroHook. Bloquer la DLL de capture NVIDIA désactive aussi la superposition de NVIDIA et très probablement RTX HDR.

**[Starlit Observatory](https://github.com/Kronir10/Starlit-Observatory)**, par Kronir (Kronir10), surveille l’utilisation de la VRAM par application, les écritures sur les disques (**Write Trails**) et la santé des SSD et des disques, et propose un widget de bureau **Stargazer** facultatif.

- Cliquez sur **Starlit Observatory** dans la barre supérieure pour le télécharger (si nécessaire) et l’ouvrir. Gérez les mises à jour automatiques, l’affichage dans la barre supérieure ou le retrait dans Paramètres → Outils & Maintenance → **Starlit Observatory** (ou avec `RHI.Cli starlit-observatory`). Write Trails et le suivi de santé des disques SATA demandent les droits d’administrateur lorsqu’ils sont activés.

**Ultra+ Mod Manager** est le gestionnaire de mods propre à l’équipe Ultra+. Cliquez dessus dans la barre supérieure pour l’ouvrir ; s’il n’est pas installé, RHI propose de télécharger la dernière version et lance son installateur.

## RHI.Cli (scripts et assistants IA)

`RHI.Cli.exe`, à côté de `RHI.exe`, permet aux scripts, utilisateurs de terminal et assistants IA de contrôler RHI.

1. Activez Paramètres → Général → **RHI.Cli (scripts et agents)**.
2. Ouvrez un terminal dans le dossier de RHI et lancez par exemple `.\RHI.Cli list` ou `.\RHI.Cli status "Cyberpunk 2077"`. En Mode Administrateur, utilisez un terminal élevé (en mode administrateur).
3. Ajoutez `--start` pour démarrer RHI minimisé s’il ne tourne pas.

Il peut lister, inspecter ou ajouter des jeux ; installer, mettre à jour ou retirer des composants et Extras (dans un jeu ou en masse dans toute la bibliothèque) ; lancer des jeux ; échanger des versions et préréglages DLSS ; changer les paramètres du pilote NVIDIA ; gérer les packs de shaders et les shaders/extensions par jeu ; optimiser des jeux ; créer et basculer des modes d’affichage ; lancer un jeu en mode sans échec ; désinstaller des jeux ; lire l’activité de jeu, les actualités et les changements récents d’un jeu ; faire des rapports de diagnostic ; et changer des paramètres. Seul votre compte Windows (et les terminaux élevés en Mode Administrateur) peut l’utiliser.

**Serveur MCP** : lancez `.\RHI.Cli mcp --start` pour connecter RHI comme serveur MCP natif dans Claude Desktop, Cursor, VS Code ou Antigravity, afin qu’un assistant IA puisse configurer vos jeux pour vous.

Toutes les commandes et outils MCP sont listés dans [docs/rhi-cli-commands.md](../rhi-cli-commands.md).

---

# Partie 13 : Référence

## Données distantes

RHI télécharge quelques fichiers depuis son dépôt GitHub afin que les correctifs atteignent tout le monde sans mise à jour de l’application :

- **Manifeste** : corrections de noms de jeux, dossiers d’installation et remplacements de moteur/API, notes et avertissements d’installation, correctifs de lancement, paramètres Engine.ini, packs de shaders et d’extensions supplémentaires, forks OptiScaler, correctifs de profils NVIDIA, la liste anti-cheat et les interrupteurs de fonctionnalités. S’il ne peut pas être téléchargé, RHI utilise la dernière copie.
- **Manifeste DLSS** : les versions DLSS et Streamline proposées dans les listes déroulantes.
- **Préréglages OptiScaler** : les préréglages prêts à l’emploi dans OptiScaler ⚙.
- **Données PCGamingWiki** : informations de moteur, d’API et de configuration pour plus de 55 000 jeux.
- **Message du jour** : affiché une fois par nouveau message, et à nouveau depuis le bouton **MOTD** ou Aide → Message du jour.
- **Durée de Vie** : combien de temps durent les jeux, pour la carte Durée de vie de Spotlight. Téléchargé uniquement tant que la carte est activée.
- **Langues** : nouvelles traductions et corrections des existantes.

## Stockage des données et journaux

Tout ce que RHI stocke se trouve dans `%LOCALAPPDATA%\RHI\`, ou dans le dossier `Data` à côté de `RHI.exe` si vous [le conservez là](#emplacement-des-données). Partout où ce guide mentionne `%LOCALAPPDATA%\RHI\`, lisez le dossier `Data` dans ce cas.

| Chemin | Contenu |
|---|---|
| `settings.json` | Tous les paramètres et choix par jeu, y compris collections, modes d’affichage et thèmes |
| `game_library.json` | Jeux détectés, manuels, masqués et favoris |
| `installed.json`, `aux_installed.json`, `luma_installed.json`, `reframework_installed.json`, `dxvk_installed.json` | Ce que RHI a installé où |
| `game_journal.json` | Vos notes de jeux et le compte de temps de jeu de RHI |
| `play_sessions.json` | Vos sessions de jeu, pour la carte Activité de jeu |
| `game_changes.json` | Ce qui a changé dans chaque jeu, pour la carte Changements récents |
| `update_log.json` | L’historique des mises à jour |
| `shader_profiles.json`, `os_presets.json`, `rtx_encore_presets.json` | Vos profils de shaders, emplacements de préréglages OptiScaler et préréglages RTX Encore |
| `nvidia_profiles_backup.json` | Sauvegarde des profils NVIDIA |
| `github_api.txt`, `steamgriddb_api.txt` | Votre jeton GitHub et clé d’API SteamGridDB |
| `artwork\` | Illustrations Spotlight, et vos couvertures et bannières personnalisées (`artwork\custom\`) |
| `inis\` | Modèles d’ini (reshade.ini, relimiter.ini, modèles OptiScaler, etc.), `reshade-presets\` et `reshade-inis\` |
| `Custom\` | Vos propres DLL ReShade, DLL DLSS/Streamline et extensions |
| `reshade\Custom\` | Vos propres shaders et textures |
| `optiscaler-custom\`, `optiscaler\saved-inis\` | Vos compilations OptiScaler personnalisées et fichiers ini enregistrés |
| `Backups\`, `StreamlineBackups\` | Paramètres remplacés par une restauration, et fichiers Streamline d’origine |
| `Languages\` | Langues téléchargées, et votre propre fichier de langue pendant que vous le testez |
| `logs\` | Journaux de session et rapports de plantage (les 10 derniers de chaque) |
| `downloads\` et dossiers de staging | Téléchargements mis en cache (pouvant être supprimés sans risque avec Purger les fichiers de staging) |

Les paramètres et enregistrements d’installation conservent une copie `.bak` et sont récupérés automatiquement si un fichier est endommagé.

Si la fenêtre de RHI cesse un jour de répondre, RHI se redémarre lui-même et rouvre le jeu que vous aviez sélectionné. S’il échoue à démarrer, il affiche une boîte de dialogue d’erreur au lieu de rester bloqué en arrière-plan.

## Emplacement des données

RHI conserve ses paramètres, journaux, caches et mods téléchargés dans l’un de ces deux emplacements :

- **AppData** (`%LOCALAPPDATA%\RHI`), le défaut.
- **Dossier d’installation** : un dossier `Data` à côté de `RHI.exe`, pour une installation autonome. Cela fonctionne aussi avec le Mode Administrateur dans Program Files.

Les nouvelles installations choisissent sur l’écran de premier lancement. Pour déplacer une installation existante, ouvrez Paramètres → Outils & Maintenance → **Emplacement des données** et déplacez-le dans un sens ou dans l’autre. RHI copie tout, redémarre, et propose de supprimer l’ancien dossier.

## Dépannage

| Problème | Solution |
|---|---|
| Téléchargements ou vérifications de mises à jour qui échouent | Ajoutez un [jeton GitHub](#ajouter-un-jeton-github-recommandé). |
| Jeu non détecté | Ajoutez son dossier sous Paramètres → Outils & Maintenance → **Bibliothèque de jeux**, cliquez sur le **+** vert à côté de la zone de recherche, ou glissez l’exe du jeu sur la fenêtre. |
| Antivirus a supprimé un téléchargement | RHI vous le dit lorsque cela arrive. Ajoutez une exclusion pour le dossier de données de RHI (`%LOCALAPPDATA%\RHI\`, ou `Data` à côté de `RHI.exe`) dans votre antivirus, puis réinstallez. |
| Le Mode Administrateur s’ouvre sans droits admin sur batterie | Désactivez et réactivez le Mode Administrateur dans Paramètres → Général (corrigé en 2.9.6.6 pour les nouvelles configurations). |
| Un avertissement VAC apparaît lors de l’installation | Le jeu est protégé par Valve Anti-Cheat. Continuez uniquement si vous jouez hors ligne. Voir [Anti-cheat et avertissements VAC](#anti-cheat-et-avertissements-vac). |
| « Dossier de jeu introuvable » lors de l’installation | Le jeu a été déplacé ou réinstallé. Cliquez sur le bouton Actualiser pour trouver le nouveau dossier, ou utilisez **Dossier d’installation › Changer** dans les paramètres du jeu (⚙ à côté de son nom). |
| Mauvais mod RenoDX associé | RenoDX ⚙ → **Correspondance de mod** → **Nom du mod Wiki**. |
| Un jeu plante ou a un rendu incorrect et vous ne savez pas pourquoi | Faites un clic droit dessus et choisissez **Lancer en mode sans échec (sans mods)**. S’il fonctionne alors, un de ses mods est en cause. Voir [Mode sans échec](#mode-sans-échec-sans-mods). |
| ReShade ne se charge pas | Vérifiez que le dossier d’installation est celui avec l’exe du jeu. Vérifiez **API graphique** dans Paramètres du jeu ⚙. Essayez un **Nom de la DLL ReShade** différent dans ReShade ⚙ → Configuration. |
| Le jeu plante avec OptiScaler et ReShade | Donnez à ReShade un nom différent (par exemple `d3d12.dll`) dans ReShade ⚙ → Configuration. |
| UE-Extended n’affiche pas de HDR | Activez le HDR dans les propres paramètres du jeu, ou activez **Engine.ini HDR** dans RenoDX ⚙ pour les jeux sans option HDR. |
| Paramètres du pilote ou DLDSR grisés | Activez le **Mode Administrateur** dans Paramètres → Général. |
| Section DLSS manquante ou obsolète | Sélectionnez le jeu et cliquez sur le bouton Actualiser. Si cela ne suffit pas : Paramètres → Outils & Maintenance → **Actualisation complète**. |
| Un jeu montre un composant comme installé alors qu’il ne l’est pas, ou le mauvais moteur ou API | Sélectionnez le jeu et faites Maj + clic sur le bouton Actualiser. Voir [Actualiser complètement un jeu](#actualiser-complètement-un-jeu). |
| « Impossible de changer les fichiers DLSS » | Fermez le jeu et réessayez. |
| La superposition de RHI ne s’ouvre pas | Activez-la dans Paramètres → Superposition & Succès. Vérifiez que le jeu n’est pas en plein écran exclusif, et que la superposition n’est pas désactivée pour ce jeu dans Paramètres du jeu ⚙. |
| G-SYNC ne fonctionne pas sur un moniteur G-SYNC Compatible | Paramètres → Paramètres du pilote → le ⚙ à côté de **G-Sync**, autorisez-le sur le moniteur, puis redémarrez Windows. |
| Besoin d’espace disque | Paramètres → Outils & Maintenance → **Purger les fichiers de staging**. |
| Signaler un problème | **Copier les journaux** (Paramètres → Outils & Maintenance) et **Copier le rapport** (Gestion), puis collez-les sur [Discord](https://discord.gg/ultraplace). |

## Composants tiers

RHI les télécharge depuis leurs sources officielles. Tout le crédit revient à leurs auteurs.

| Composant | Auteur | Licence |
|---|---|---|
| [ReShade](https://reshade.me) | crosire | [BSD 3-Clause](https://github.com/crosire/reshade/blob/main/LICENSE.md) |
| [ReShade Async](https://github.com/MohannedElfatih/reshade) | MohannedElfatih | [BSD 3-Clause](https://github.com/MohannedElfatih/reshade) |
| [RenoDX](https://github.com/clshortfuse/renodx) | clshortfuse & contributeurs | [MIT](https://github.com/clshortfuse/renodx/blob/main/LICENSE) |
| [RenoDX UE-Extended](https://github.com/marat569/renodx) | Marat | Voir le dépôt |
| [RenoDX Unity](https://github.com/NotVoosh/renodx-unity) | NotVoosh | Voir le dépôt |
| [Luma Framework](https://github.com/Filoppi/Luma-Framework) | Pumbo (Filoppi) & contributeurs | Source disponible |
| [ReLimiter](https://github.com/RankFTW/ReLimiter) | RankFTW | Source disponible |
| [Display Commander](https://github.com/pmnoxx/display-commander) | pmnoxx | [GPL-3](https://github.com/pmnoxx/display-commander/blob/main/LICENSE) |
| [RE Framework](https://github.com/praydog/REFramework-nightly) | praydog | [MIT](https://github.com/praydog/REFramework/blob/master/LICENSE) |
| [OptiScaler](https://github.com/optiscaler/OptiScaler) et [OptiPatcher](https://github.com/optiscaler/OptiPatcher) | Contributeurs OptiScaler | Voir le dépôt |
| [Fork DLSS NR d’OptiScaler](https://github.com/wilsjo2/OptiScaler-DLSSNR-PreSR-Multipass) | wilsjo2 | Voir le dépôt |
| [Fork F5 DLSSNR d’OptiScaler](https://github.com/janblade/OptiScaler-F5-DLSSNR-Multipass) | janblade | Voir le dépôt |
| [Fork Feeder NR d’OptiScaler](https://github.com/jlrouzies-fr/OptiScaler-DLSSNR-PreSR-Multipass) | jlrouzies-fr | Voir le dépôt |
| [OptiScaler Venom](https://github.com/LorenzoKy/Optiscaler-Venom) | LorenzoKy | Voir le dépôt |
| [OptiScaler NR PreSR MFG](https://github.com/ShyVortex/OptiScaler-NR-PreSR-MFG) | ShyVortex | Voir le dépôt |
| [OpenNR OptiScaler](https://github.com/MatheusFerreiraS/OpenNR-OptiScaler) | MatheusFerreiraS | Voir le dépôt |
| [ANR FG](https://github.com/apex-compute/ANR) | Apex Compute | Code source fermé |
| [DXVK](https://github.com/doitsujin/dxvk) | doitsujin & contributeurs | [Zlib](https://github.com/doitsujin/dxvk/blob/master/LICENSE) |
| [DXVK HDR-mod](https://github.com/EndlesslyFlowering/dxvk) | EndlesslyFlowering (Lilium) | [Zlib](https://github.com/EndlesslyFlowering/dxvk/blob/HDR-mod/LICENSE) |
| [dgVoodoo2](https://github.com/dege-diosg/dgVoodoo2) | Dege | Freeware |
| [Ultimate ASI Loader](https://github.com/ThirteenAG/Ultimate-ASI-Loader) | ThirteenAG | Voir le dépôt |
| [GITC Uplift](https://github.com/ghostinthecamera/GITC-Uplift) | ghostinthecamera | Voir le dépôt |
| [NR Nexus](https://github.com/williamstosh/DLSS5-NR-Nexus) | williamstosh | Voir le dépôt |
| [DLSS5 Feeder](https://github.com/jlrouzies-fr/DLSS5-Feeder) | jlrouzies-fr | Voir le dépôt |
| [DLSS5 DX11 Bridge](https://github.com/NIGos/dlss5-bridge) | NIGos | Voir le dépôt |
| [DLSS 5 Neural Sliders](https://github.com/speedlemur/dlss5-neural-sliders) | speedlemur | Voir le dépôt |
| [FoveatedDLSS5](https://github.com/maximedgoulet/FoveatedDLSS5) | maximedgoulet | Voir le dépôt |
| [DLSSNR Cost Scaler](https://github.com/xenmods/DLSSNR-Cost-Scaler) | xenmods | Voir le dépôt |
| [HSF](https://github.com/Capt-Hunter/HSF) | Capt-Hunter | Voir le dépôt |
| [RTX Encore](https://github.com/SilyNoMeta/rtx-encore) | SilyNoMeta | Code source fermé |
| [Universal MFG Unlocker](https://github.com/dashdogy/MFG-Unlocker) | dashdogy | Voir le dépôt |
| [MFG Unlock](https://github.com/mavismmg/MFGAdaUnlock-RenoDx) | mavismmg | Voir le dépôt |
| [DLSSG for SM86](https://github.com/sdli1995/dlssg_for_sm86) | sdli1995 | Code source fermé |
| [BFI Presenter](https://github.com/artzox/BFI-Presenter) | artzox | Voir le dépôt |
| [HDR Bridge](https://github.com/danyalziakhan/hdrbridge) | Danyal Zia Khan | MIT |
| [Unity Upscaler Bridge](https://github.com/cdozdil/UnityUpscalerBridge) | cdozdil | GPL-3.0 |
| [URTI](https://github.com/Skynizz/URTI) | Skynizz | Voir le dépôt |
| [CRCGI](https://github.com/FlibbertigibbetLollygagger/CRCGI-Compensated-Radiance-Cascade-SSGI) | FlibbertigibbetLollygagger | Voir le dépôt |
| [FrameWarp (XPAR)](https://github.com/xPoiler/Reshade-Asynchronous-Reprojection) | xPoiler | Voir le dépôt |
| [Reflex2Warp](https://github.com/JeanueOW/reflex2warp) | JeanueOW | MIT |
| [Anti-Deadzone Manager](https://github.com/RicardoMercy/Anti-Deadzone-Manager) | RicardoMercy | MIT |
| [Gyro4All](https://github.com/gfgerard/Gyro4All) | gfgerard | Voir le dépôt |
| [ZeroHook](https://github.com/GS-ZeroHook/ZeroHook) | GS | Voir le dépôt |
| [Starlit Observatory](https://github.com/Kronir10/Starlit-Observatory) | Kronir (Kronir10) | Voir le dépôt |
| Ultra+ Mod Manager | L’équipe Ultra+ | Voir le site |
| [iMMERSE](https://github.com/martymcmodding/iMMERSE) (LaunchPad) | Marty McFly | Voir le dépôt |
| [7-Zip](https://www.7-zip.org/) | Igor Pavlov | [LGPL-2.1 / BSD-3-Clause](https://www.7-zip.org/license.txt) |

Les fichiers NVIDIA DLSS et Streamline sont la propriété de NVIDIA. Les packs de shaders sont l’œuvre de leurs auteurs ; chaque pack renvoie vers sa source dans le sélecteur de shaders. La base de données de mods RenoDX de RHI a été réalisée par Scrungus. Les données de jeux proviennent de [PCGamingWiki](https://www.pcgamingwiki.com) et de la [HDR Gaming Database](https://github.com/KoKlusz/HDR-Gaming-Database), la durée de vie de [IGDB](https://www.igdb.com), et les illustrations supplémentaires de [SteamGridDB](https://www.steamgriddb.com).
