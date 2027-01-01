## 0.7.2
- Correction de l'actualisation de la file d'impression : actualisation du cache du spooler et rafraîchissement périodique des travaux.

## 0.7.1
- Mise à jour intégrée depuis les releases GitHub (NyPrinter.Update.exe), avec SHA-256, signature facultative, sauvegarde et restauration.

## 0.6.0
- Test des encres (Maintenance) : quatre carrés de 1 cm envoyés directement à l’imprimante sélectionnée.
- Aperçu avant impression : la fenêtre Windows reçoit désormais les pages (NAPS2.Windows.Printing 0.9.0, MIT).
- Vérification au démarrage de la dernière release stable GitHub (seul accès Internet ; aucun téléchargement).

## 0.5.2
- Journal des alertes et historique : les colonnes s’affichent au lieu du texte brut des objets.
- Bouton du pilote : copie du lien officiel. Confirmation avant la page web de l’imprimante.
- Découverte : communauté `public` seulement, VPN et cartes virtuelles isolées exclus, réponses filtrées.
- SNMP : réponses validées, textes nettoyés, durée bornée.
- rundll32 appelé par son chemin système ; rendu PDF borné ; télémétrie de la CLI .NET désactivée.

## 0.5.0
- Découverte des imprimantes réseau (mDNS et SNMP), sélection partagée, saisie manuelle conservée.
- Consommables et bacs papier présentés visuellement.
- Maintenance : fonctions Windows en haut, fonctions avancées sous un séparateur, journal des alertes.
- Correction : pour un bac de récupération, la valeur SNMP est l’espace libre, pas le remplissage.

## 0.4.0
- Boutons : survol, clic et état désactivé aux couleurs NyPrinter.
- ComboBox : toute la surface cliquable, flèche dans sa propre colonne.
- Consommables, bacs papier et alertes via SNMP v2c/v1 (lecture seule).
- Lien vers le site officiel du constructeur pour les pilotes.
- Page web locale de l’imprimante.

# Changelog

## 0.3.0
- Corrigé l’affichage des noms dans les sélecteurs d’imprimante et de scanner.
- Revu l’alignement des onglets et le placement vertical du contenu.
- Refonte de la page Scanner : réglages défilables indépendamment, aperçu fixe et image défilable avec zoom.
- L’aperçu conserve l’acquisition complète en mémoire ; l’enregistrement réutilise le buffer si le scanner et les paramètres n’ont pas changé.
- Ajout du traitement logiciel de luminosité, contraste, netteté, réduction du bruit, gamma, saturation et seuil noir et blanc.
- Ajout de l’export PDF compressé et de l’assemblage de plusieurs pages.
- Ajout de messages localisés pour l’aperçu et l’export PDF.
- Mise à jour de la documentation et de la version.

## 0.2.0
- Ajout d'un historique local optionnel, désactivé par défaut.
- Ajout de la rétention 7/30/90 jours ou illimitée, avec plafond de 512 Ko.
- Ajout de la détection WIA des scanners et de l'acquisition JPEG.
- Ajout des pages Scanner et Historique.
- Les pages Consommables et Maintenance expliquent clairement les fonctions non encore disponibles.
- Version et documentation mises à jour.

## 0.1.0
- Première base : imprimantes Windows, impression, file d’attente, annulation, thèmes et langues.
