using System.Globalization;

namespace RenoDXCommander;

public sealed partial class SetupWindow
{
    // Keep the original English copy as the lookup key so untranslated text remains readable.
    // This covers the first-run flow; other windows can use the same pattern as they are localized.
    private static readonly Dictionary<string, string> French = new(StringComparer.Ordinal)
    {
        ["RHI Setup"] = "Configuration de RHI",
        ["Welcome to RHI"] = "Bienvenue dans RHI",
        ["RHI installs and keeps up to date ReShade, RenoDX, frame limiters and more for every game on your PC. Three quick choices and you're in."] = "RHI installe et met à jour ReShade, RenoDX, les limiteurs d’images et d’autres composants pour vos jeux PC. Quelques choix rapides suffisent pour commencer.",
        ["You can change all of this later in Settings."] = "Vous pourrez modifier ces choix plus tard dans les paramètres.",
        ["Get started"] = "Commencer",
        ["How should RHI handle ReShade?"] = "Comment RHI doit-il gérer ReShade ?",
        ["Your backup brings back the choice you made before."] = "Votre sauvegarde rétablira votre choix précédent.",
        ["Manage it for me"] = "Laisser RHI s’en charger",
        ["Installs and updates ReShade in each game with the right DLL name, and keeps your shader packs in every game. Shaders already in a game folder are backed up first."] = "Installe et met à jour ReShade dans chaque jeu avec le bon nom de DLL, et maintient vos packs de shaders. Les shaders déjà présents sont d’abord sauvegardés.",
        ["I'll manage it myself"] = "Je m’en chargerai moi-même",
        ["For a hand-tuned ReShade setup. RHI won't install, update or change ReShade or shaders in your games."] = "Pour une configuration ReShade personnalisée. RHI n’installera, ne mettra à jour et ne modifiera ni ReShade ni les shaders de vos jeux.",
        ["Recommended"] = "Recommandé",
        ["Add a GitHub token"] = "Ajouter un jeton GitHub",
        ["RHI downloads from GitHub. Without a token it can only ask GitHub 60 times an hour, and with a big library installs and update checks can fail until the hour is up. A free token raises that to 5,000."] = "RHI télécharge des fichiers depuis GitHub. Sans jeton, la limite est de 60 requêtes par heure ; avec beaucoup de jeux, les installations et les vérifications peuvent échouer jusqu’à l’heure suivante. Un jeton gratuit porte cette limite à 5 000.",
        ["1.  Open GitHub and choose Generate token. Any name and expiry; leave every box unticked."] = "1.  Ouvrez GitHub et choisissez Generate token. Choisissez un nom et une date d’expiration, sans cocher aucune autorisation.",
        ["2.  Copy the token and paste it below."] = "2.  Copiez le jeton et collez-le ci-dessous.",
        ["Make a token on GitHub"] = "Créer un jeton sur GitHub",
        ["Check and save"] = "Vérifier et enregistrer",
        ["Optional. Kept on this PC only (not in backups). Add or change it later in Settings › Accounts & Data."] = "Facultatif. Le jeton reste sur ce PC et n’est pas inclus dans les sauvegardes. Vous pourrez l’ajouter ou le modifier dans Paramètres › Comptes et données.",
        ["Checking..."] = "Vérification…",
        ["That doesn't look like a GitHub token (they start with ghp_ or github_pat_). Checking it anyway..."] = "Cela ne ressemble pas à un jeton GitHub (il commence normalement par ghp_ ou github_pat_). Vérification en cours…",
        ["The token couldn't be saved."] = "Le jeton n’a pas pu être enregistré.",
        ["Enter a token first."] = "Saisissez d’abord un jeton.",
        ["GitHub didn't accept this token. Check you copied all of it, and that it hasn't expired."] = "GitHub a refusé ce jeton. Vérifiez qu’il a été copié entièrement et qu’il n’a pas expiré.",
        ["RHI couldn't reach GitHub to check the token. Check your connection and try again."] = "RHI n’a pas pu contacter GitHub pour vérifier le jeton. Vérifiez votre connexion et réessayez.",
        ["The token couldn't be saved:"] = "Le jeton n’a pas pu être enregistré :",
        [" Clear the box to carry on without one."] = " Videz le champ pour continuer sans jeton.",
        ["Saved."] = "Enregistré.",
        ["The file couldn't be read:"] = "Le fichier n’a pas pu être lu :",
        ["The backup couldn't be restored:"] = "La sauvegarde n’a pas pu être restaurée :",
        ["Coming from another PC, or a reformat?"] = "Vous changez de PC ou avez réinstallé Windows ?",
        ["Restore a backup made in Settings › Tools & Maintenance › Backup and restore. Your settings, collections and per-game choices come back, and once your games are found RHI offers to install everything again."] = "Restaurez une sauvegarde créée dans Paramètres › Outils et maintenance › Sauvegarde et restauration. Vos paramètres, collections et choix par jeu seront rétablis. Une fois vos jeux détectés, RHI proposera de tout réinstaller.",
        ["Choose a backup..."] = "Choisir une sauvegarde…",
        ["Don't restore"] = "Ne pas restaurer",
        ["Choose another..."] = "Choisir une autre sauvegarde…",
        ["Restore and get started"] = "Restaurer et commencer",
        ["RHI restores your settings, then lists what to reinstall once your games are found."] = "RHI restaurera vos paramètres, puis indiquera les composants à réinstaller après la détection des jeux.",
    };

    private static string L(string english) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr"
            && French.TryGetValue(english, out var translated) ? translated : english;

    private static string TokenError(string? error)
    {
        if (error == null) return L("The token couldn't be saved.");
        const string prefix = "The token couldn't be saved: ";
        return error.StartsWith(prefix, StringComparison.Ordinal)
            ? L("The token couldn't be saved:") + " " + error[prefix.Length..]
            : L(error);
    }
}
