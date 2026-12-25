---
id: owner-connect-pok
type: article
title: "Connect your POK account for card deposits"
topic: "Payments and deposits"
audiences: ["owner"]
route: "/studios/me?section=money"
keywords: ["pok", "connect pok", "card payments", "keyId", "keySecret", "merchant id", "payment provider", "api key", "e-payments", "lost key secret", "card deposits not switched on", "disconnect pok", "remove pok", "unlink pok", "stop card deposits", "automatic withdrawal", "auto withdraw", "withdraw", "accept card payments", "clients only see cash", "enable online payment", "link my bank cards", "card option missing", "setup pok keys", "change pok account"]
related: ["owner-card-money-flow", "owner-payments", "owner-payment-create"]
status: published
suggested: true
targets: ["card-deposits-pok"]
---

## Summary

Connect your studio's own POK merchant account so clients can pay deposits by card — every studio brings its own account, there's no shared platform account.

## Steps

1. In your POK merchant dashboard, open E-payments → API Keys.
2. Create an API key (enter a Tag and a Description, then confirm). POK then shows your Merchant ID, Key ID and Key Secret once, so copy all three before you close that window.
3. In TattooOS, go to Studio Settings, open "Payments and artist pay" and find the "Card deposits — POK" card.
4. Paste in your Merchant ID, Key ID and Key Secret, then click "Connect".

## Tips

- Your Key Secret goes straight into our secrets vault and is never shown again after you connect. Only your Merchant ID stays visible, so you can check which account is connected.
- Until you connect an account, the Card option is unavailable at checkout and clients see Cash only.
- If the card says "Card deposits aren't switched on in TattooOS yet", you can still link your POK account now. Clients see Cash only until card deposits go live in TattooOS — nothing else is needed from you.
- Want to switch to a different POK account? Click "Reconnect / change account" and enter the new credentials. They replace the old ones.
- Card deposits settle directly to your own merchant account — TattooOS never takes a commission or fee from any client deposit, card or cash, now or in the future. POK charges you its own card fee; "Where card deposit money goes" explains when, how much refunds cost, and where to see every figure.
- The card also reminds you that refunds are paid out of your POK Balance: an automatic withdrawal in POK that empties the Balance can leave it negative when a refund lands afterwards.
- For now, turn off automatic withdrawal in POK Business and move money to your bank by hand. That way there's always Balance left to cover a refund. We'll update this once POK confirms how refunds and automatic withdrawal work together.
- POK takes card deposits in ALL and EUR — the two currencies a studio can choose. If a studio was set up earlier in another currency, it shows Cash only even after you connect, until it switches to ALL or EUR.
- Lost your Key Secret? POK only shows it once. Create a new API key in POK, reconnect here with the new values, then delete the old key in POK.
- To stop taking card deposits, click "Disconnect POK" on the same card and confirm. Clients then pay deposits in cash, and your keys are deleted from TattooOS. Delete the API key in POK Business too (E-payments → API Keys).
- Disconnecting is refused while a card payment is still in progress: a deposit a client is paying or one that is held, or a gift card or package purchase that isn't confirmed yet. Finish or cancel those first, then disconnect.
- If paid card payments can still be refunded, the confirmation says how many: after disconnecting, only POK Business can refund them, not TattooOS.
- Clients' saved cards at your studio are removed when you disconnect, because they can't be charged without your keys. The confirmation says how many.
- If connecting says our secure key store is temporarily unavailable, nothing was saved. Wait a few minutes and connect again. While that lasts, clients see card payments as temporarily unavailable and can still pay in cash. Your stored keys aren't affected.
- When you click "Connect", TattooOS first checks your Key ID and Key Secret with POK ("Checking with POK…"). If POK doesn't accept them, nothing is saved, and you see what to do. Your current connection, if you have one, stays as it was. Keys from POK's test system and from its live system aren't interchangeable.
- TattooOS also checks that the Merchant ID belongs to those keys. If it doesn't, nothing is saved, and we ask you to copy the Merchant ID from the same API key window as the two keys.
- If connecting says TattooOS couldn't reach POK, nothing was saved. Try again in a few minutes.
- POK Business may open in Albanian. E-payments is "Pagesat Online" there, and you can switch the language at the bottom of the left menu.
- Treat the Key Secret like a password. Don't take a screenshot of the window that shows it or send it to anyone. If it was shared, create a new key and delete the old one.

## Warnings

- Use your POK production credentials, not the staging/sandbox pair. Sandbox keys won't process real payments.
- POK only opens merchant accounts for businesses registered in Albania. If your studio isn't registered there, you won't be able to get POK credentials to connect — use Cash for deposits instead.
