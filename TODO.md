# Cos'è Poor Man's Pedal e cosa c'é ora
- Poor Man's Pedal è una mia app per utilizzare il telefono come se fosse un pedale per controllare MIDI message sends, simulare keystrokes, ed altro.
- Nella versione attuale, si collega ad un'app Android che fa cose. L'app e Poor Man's Pedal sono completamente scollegate, ora come ora.
- L'app android fornisce semplicemente una superficie premibile (es. due pulsantoni) con cui divide tutto lo schermo, in fullscreen: sono semplicemente due tasti mappabili, che vengono ricevuto dall'app desktop.
- Ora come ora l'app si collega tramite UDP

# Quello che vorrei fare io ed ottenere
- Lo schermo del telefono semplicemente proietta una schermata. Il contenuto della schermata non è controllato dall'app mobile, bensì dall'app desktop. L'app mobile fornisce semplicemente le coordinate del tocco, e l'app desktop sa cosa si sta toccando.
- In questo modo, il contenuto della view nell'app mobile è completamente personalizzabile dall'app desktop.
- Anzi, sarebbe terribilmente bello che un giorno all'app si potessero collegare tanti telefoni contemporaneamente, e inviare loro diverse schermate, o anche la stessa.


Per ora, pianifichiamo, e facciamo wayfinding:
- Non è nemmeno detto che serva un'app dedicata, magari c'é una cosa come scrcpy ma al contrario (telefono visualizza una schermata controllata da computer, o un pezzo di schermo del computer) che possiamo riutilizzare.
    - Per esempio potrebbe essere che da windows uno si crei due desktop, uno lo invia al telefono...
- La connessione. Vorrei che fosse possibile fare sia da wifi che da USB. Bluetooth no, troppo lag, e dato che l'app dovrebbe essere utilizzabile anche per scopi musicali, non mi pare una bella idea.

---

Mi piacerebbe riscrivere l'app in Rust, o comunque renderla cross-platform, successivamente. Per ora continuiamo su C#