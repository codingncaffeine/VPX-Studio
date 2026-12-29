# Privacy

VPX Studio works without an account, and nothing about you or your games is sent anywhere unless you sign in to an online profile. This page describes what the online part sends, keeps and shows.

## Signing in

You sign in with Discord or GitHub in your own browser. They tell the server your account number and nothing is changed in your account. VPX Studio never sees your password.

The server doesn't keep your name, your email address or your account number. It keeps a scrambled version of the account number, which can't be turned back into the original, so that it recognizes you the next time.

## What the server keeps

- Your three initials, the picture you picked, and your place if you chose one.
- Your friend code and the friends you've added.
- The day you signed up, and when your copy of the app last used its key.
- The scores and achievements you've sent.

## What is sent when you play

Scores and achievements are only sent after you turn on "Send my scores and achievements" in your profile. You can turn it off again at any time. While it's on, these things are sent for a table with an online leaderboard:

- When a game starts: which table it is.
- When you close the table: your score, your achievements on that table and for your whole collection, how long you played, the name of the ROM, and how long the machine ran by its own clock.
- A checksum of the table's file and of the script beside it, and whether ball control, thrown balls or your own physics were switched on. These help to keep the leaderboards fair.
- For some of the best scores, a recording of which of the machine's switches closed and when. The game can be played back from it to check the score.

File names, folders, your list of tables and anything else on your computer are never sent.

Opening a leaderboard or the Friends tab asks the server for the scores to show, so it learns which table you're looking at. It doesn't keep that.

## What others can see

Everyone can see your initials, your picture, your place, your best scores with their dates, and how many achievements you have. Nobody can see your friend code or who your friends are.

## Where it is kept

The server runs at Cloudflare. Like any website, it receives your network address with each request. The server uses it to limit how many requests come from one place and doesn't store it. Cloudflare handles it under its own privacy policy.

There are no ads and no trackers, and nothing is sold or passed on.

## Deleting your account

Open your profile and choose "Delete my online account". Your profile, scores, achievements, recordings and friends are removed from the server right away. Backup copies of the database are made from time to time in case something breaks. The last twelve are kept privately, so your data can stay in one of them until newer ones replace it.

Your own scores and achievements on your computer stay where they are.

## Other connections

Without an account, VPX Studio still downloads the table list and pictures, asks GitHub for new versions of itself and of Visual Pinball, and it signs in to the table sites you give it a login for. Those sites receive your network address and what you ask them for, as they would from a browser.

## Questions

Open an issue at <https://github.com/codingncaffeine/VPX-Studio/issues>. Issues are public, so please don't put your friend code or anything private in one.
