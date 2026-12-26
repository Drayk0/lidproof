<img src="docs/icon.png" width="96" alt="">

# Lidproof

**Ferme le capot. Ça continue.**

Garde ton ordinateur portable allumé, capot fermé. Pour un téléchargement, une tâche longue, de la musique ou un agent de code qui a encore besoin de quelques heures.

Une petite icône, sur **macOS** et **Windows**. Gratuit, sans compte, sans collecte de données.

[**Télécharger pour Mac**](https://github.com/Drayk0/lidproof/releases/latest/download/Lidproof.dmg) · [**Télécharger pour Windows**](https://github.com/Drayk0/lidproof/releases/latest/download/Lidproof.exe) · [English](README.md)

![Le menu de Lidproof sur macOS et sur Windows](docs/screenshot.fr.png)

## Ce que ça fait

- Garde l'ordinateur éveillé 1, 4 ou 12 heures, ou jusqu'à ce que tu coupes
- Affiche le temps restant dans la barre des menus du Mac, ou au survol de l'icône sur Windows
- Se coupe tout seul sous 20 % de batterie, et prévient sous 30 %
- Sur Mac, se coupe aussi si la machine chauffe trop
- Remet tes réglages de veille quand il s'arrête
- En français et en anglais, selon la langue du système

> [!WARNING]
> Un portable qui tourne capot fermé chauffe plus. Laisse-le à l'air libre, jamais dans un sac.

## Installer sur Mac

macOS 14 ou plus récent, Apple Silicon ou Intel.

1. [Télécharge Lidproof.dmg](https://github.com/Drayk0/lidproof/releases/latest/download/Lidproof.dmg), ouvre-le et glisse **Lidproof** sur le dossier Applications.
2. Ouvre-le. macOS le bloque la première fois, car l'appli n'est pas notariée par Apple. Clique sur **Terminé**.
3. Va dans **Réglages Système › Confidentialité et sécurité**, descends et clique sur **Ouvrir quand même**.

Ou fais tout avec une seule commande dans le Terminal, sans cet avertissement :

```sh
curl -fsSL https://raw.githubusercontent.com/Drayk0/lidproof/main/install.sh | bash
```

L'icône d'ordinateur apparaît dans la barre des menus. Si tu ne la vois pas, macOS l'a rangée derrière la flèche **«** : clique dessus, puis fais glisser l'icône hors de là en tenant ⌘.

À la première activation, Lidproof demande un mot de passe administrateur. [Voici pourquoi.](#comment-ça-marche)

## Installer sur Windows

Windows 10 ou 11.

1. [Télécharge Lidproof.exe](https://github.com/Drayk0/lidproof/releases/latest/download/Lidproof.exe) et ouvre-le. Si Windows affiche un avertissement bleu, clique sur **Informations complémentaires**, puis **Exécuter quand même** : l'appli n'est pas signée.
2. Clique sur **Installer**. L'icône est en bas à droite, derrière la flèche **^** si Windows la cache.

Pas besoin d'être administrateur. Lidproof est ensuite dans le menu Démarrer et dans les applications installées de Windows.

## Mises à jour

Une fois par jour, Lidproof demande à GitHub s'il y a une nouvelle version. Tu choisis la suite dans **Réglages**, dans son menu :

- **Me prévenir** (par défaut) : une notification qui ouvre la page de la version. Rien ne s'installe sans toi.
- **Installer automatiquement** : la mise à jour s'installe quand Lidproof est désactivé.
- **Ne jamais vérifier** : Lidproof n'utilise jamais le réseau.

Une mise à jour ne s'installe que si elle porte la signature du développeur.

## Comment ça marche

**macOS.** Un seul réglage du système garde un Mac éveillé capot fermé : `pmset disablesleep`, réservé aux administrateurs. Avec ton mot de passe, Lidproof ajoute une règle dans `/etc/sudoers.d/lidproof` qui autorise deux commandes exactes et rien d'autre : activer ce réglage, et le désactiver.

**Windows.** Lidproof demande à Windows de ne pas se mettre en veille tant qu'il est activé. Sur un portable, il règle aussi le capot sur « Ne rien faire », puis remet ton choix.

Si l'appli plante, l'ordinateur peut de nouveau se mettre en veille tout de suite. Après une coupure de courant, ou pour remettre le réglage du capot sur Windows après un plantage, c'est fait à la prochaine ouverture de Lidproof : c'est pour ça qu'il se lance avec ta session.

Windows ne donne pas la température aux applis ordinaires : il n'y a donc pas de protection contre la chauffe. La partie capot a été testée sur des machines virtuelles, pas encore sur un vrai portable : si elle ne marche pas sur le tien, [signale-le ici](https://github.com/Drayk0/lidproof/issues).

## Désinstaller

Dans le menu de Lidproof, choisis **Réglages › Désinstaller Lidproof…** Il remet tes réglages de veille et enlève tout ce qu'il a ajouté. Sur Windows, tu peux aussi passer par les applications installées.

Sur Mac, si Lidproof est déjà à la corbeille, ceci enlève ce qui reste :

```sh
sudo rm /etc/sudoers.d/lidproof
defaults delete io.github.drayk0.lidproof
```

## Le compiler soi-même

```sh
mac/build.sh        # demande Xcode 15.3 ou plus récent
```

```bat
windows\build.cmd   :: ne demande rien, utilise le compilateur fourni avec Windows
```

Les fichiers à télécharger sont [compilés par GitHub](https://github.com/Drayk0/lidproof/actions) à partir du code visible ici, et testés là-bas à chaque modification.

## Licence

[MIT](LICENSE)
