<p align="center">
  <img src="assets/logo.svg" width="112" alt="Tapeloop Logo">
</p>

<h1 align="center">Tapeloop</h1>

<p align="center">
  Fernbedienung für die Musik am Windows-PC – direkt vom iPhone.<br>
  Ersatz für iTunes Remote, funktioniert mit der Apple-Music-App aus dem Microsoft Store.
</p>

<p align="center">
  <a href="https://github.com/mllsm66/Tapeloop-App/releases/latest/download/Tapeloop-Setup.exe">
    <img src="https://img.shields.io/badge/Download-Tapeloop--Setup.exe-0D1226?style=for-the-badge" alt="Download Tapeloop-Setup.exe">
  </a>
</p>

<p align="center">
  <img src="docs/player.png" width="250" alt="Wiedergabe im dunklen Modus">
  <img src="docs/player-light.png" width="250" alt="Wiedergabe im hellen Modus">
  <img src="docs/settings.png" width="250" alt="Einstellungen">
</p>

## Was es kann

- Play/Pause, vor, zurück und Spulen, mit Titel, Interpret und Cover
- Lautstärke des PCs und von Apple Music getrennt regeln
- Steuert jede Wiedergabe am PC (Spotify, Browser, VLC …). Läuft Apple Music, hat Apple Music immer Vorrang, auch wenn es pausiert ist
- Optional auf dem Sperrbildschirm und im Kontrollzentrum des iPhones (Einstellungen → „Auf Sperrbildschirm anzeigen“)
- Einstellungen mit Anzeige des gekoppelten PCs und „Entkoppeln“
- Hell und dunkel, passend zum iPhone
- Kein App Store, kein Konto, keine Cloud: alles bleibt im Heimnetz

## So funktioniert es

Auf dem PC läuft ein kleines Programm in der Taskleiste. Es liest die Wiedergabe über die Windows-Medienschnittstelle aus und stellt die Web-App im Heimnetz bereit. Auf dem iPhone öffnest du die Web-App in Safari und legst sie auf den Home-Bildschirm.

Das Programm braucht kaum Ressourcen: Es arbeitet nur, wenn die Web-App offen ist und fragt dann einmal pro Sekunde den Status ab. Ohne offene Web-App tut es nichts.

## Einrichten

1. `Tapeloop-Setup.exe` herunterladen und installieren. Windows zeigt beim ersten Start eventuell „Unbekannter Herausgeber“ an, weil der Installer nicht signiert ist: **Weitere Informationen → Trotzdem ausführen**.
2. Nach der Installation öffnet sich die Kopplungsseite automatisch im Browser. Später geht das per **Doppelklick** auf das Symbol in der Taskleiste.
3. Den QR-Code mit der iPhone-Kamera scannen. Safari öffnet die Web-App.
4. In Safari **Teilen → Zum Home-Bildschirm**.
5. Tapeloop vom Home-Bildschirm öffnen und den 6-stelligen Code von der Kopplungsseite eingeben.

Der Code gilt 5 Minuten und nur einmal. Nach 5 falschen Versuchen ist er ungültig.

### Taskleisten-Menü (Rechtsklick)

- **iPhone koppeln …** – Kopplungsseite öffnen
- **Alle iPhones abmelden** – alle gekoppelten Geräte entfernen
- **Mit Windows starten** – Autostart an/aus
- **Protokoll öffnen** – zeigt das Fehlerprotokoll im Editor
- **Beenden**

## Voraussetzungen

- Windows 10 (Version 1809 oder neuer) oder Windows 11, 64 Bit
- iPhone im **gleichen Netzwerk** wie der PC
- Windows-Netzwerkprofil **Privat**. In öffentlichen Netzen blockiert die Firewall-Regel den Zugriff absichtlich. Die Kopplungsseite warnt, wenn das Netzwerk auf „Öffentlich“ steht. Ändern unter *Einstellungen → Netzwerk und Internet → Eigenschaften → Netzwerkprofil*.
- **In Schul-, Uni-, Firmen- oder öffentlichen Netzen das Netzwerk nicht auf „Privat“ stellen.** Sonst ist dein PC für alle anderen in diesem Netz sichtbar. Tapeloop ist fürs Heimnetz gedacht.

## Fehlerbehebung

| Problem | Lösung |
| --- | --- |
| iPhone zeigt „PC nicht erreichbar“ | Läuft Tapeloop (Symbol in der Taskleiste)? Gleiches WLAN? Netzwerkprofil „Privat“? |
| Kopplungsseite warnt „nur auf diesem PC erreichbar“ | Tapeloop neu installieren. Der Installer richtet die Freigabe für Port 47811 ein. |
| Kein Apple-Music-Lautstärkeregler | Der Regler erscheint, sobald Apple Music Ton ausgibt. |
| Kein Cover | Manche Apps liefern Cover erst nach ein paar Sekunden oder gar nicht. Tapeloop fragt alle 3 Sekunden erneut; bei Apple Music sucht es das Cover zusätzlich über die iTunes-Suche. |
| Spulen geht nicht | Manche Apps erlauben das Spulen über Windows nicht. Der Regler ist dann ausgegraut. |

Ein Protokoll liegt unter `%APPDATA%\Tapeloop\log.txt`. Es enthält nur technische Fehlermeldungen, keine Titel und keine Codes.

## Sicherheit und Datenschutz

- Die Web-App ist nur im lokalen Netz erreichbar (Port 47811, Firewall nur für private Netze).
- Steuern darf nur ein gekoppeltes Gerät. Es bekommt ein zufälliges Token als HttpOnly-Cookie. Auf dem PC liegen nur SHA-256-Hashes davon (`%APPDATA%\Tapeloop\devices.txt`).
- Die Kopplungsseite und der Code sind nur am PC selbst abrufbar, nicht aus dem Netz.
- Die Verbindung im Heimnetz ist unverschlüsselt (HTTP). Wer im selben WLAN mitschneidet, könnte das Token sehen. Für ein Heimnetz ist das vertretbar; in fremden Netzen bleibt der Zugriff durch die Firewall gesperrt.
- Liefert Apple Music kein Cover an Windows, fragt Tapeloop es bei Apples öffentlicher iTunes-Suche ab (`itunes.apple.com`, Bilder von `mzstatic.com`). Dabei gehen nur Titel, Interpret und Album des gerade laufenden Apple-Music-Titels an Apple, sonst nichts und an niemanden sonst.
- Keine Tracker, keine externen Schriften oder Skripte in der Web-App.
- „Auf Sperrbildschirm anzeigen“ spielt auf dem iPhone eine stille Tonspur ab, damit iOS die Steuerung anzeigt. Andere Audio-Apps auf dem iPhone werden dabei pausiert.

## Selbst bauen

Gebaut wird unter Linux, ohne Windows und ohne GitHub Actions:

```bash
sudo apt install mono-devel nsis librsvg2-bin imagemagick
./build.sh            # erzeugt dist/Tapeloop-Setup.exe und die SHA-256-Prüfsumme
tests/smoke.sh        # testet Webserver und Kopplung unter Mono
tools/mock_server.py  # Web-App mit Beispieldaten auf http://127.0.0.1:47811 ansehen
```

Die Exe läuft auf dem .NET Framework 4.8, das in Windows 10/11 schon enthalten ist. Es muss nichts zusätzlich installiert werden.

## Lizenz

MIT, siehe [LICENSE](LICENSE). Verwendete Fremdbestandteile und Markenhinweise: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Apple Music und iTunes sind Marken von Apple Inc., Windows ist eine Marke der Microsoft Corporation. Tapeloop ist mit keinem dieser Unternehmen verbunden.
