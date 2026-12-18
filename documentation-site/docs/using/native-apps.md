---
title: Connect the Native App
description: Download Prismedia for iPhone, iPad, and Apple TV from the App Store, connect to your server, and use your library and shared progress.
---

# Connect the Native App

The native app connects to the same Prismedia server as the web app. Your library and account live on that server; installing a client does not create a server or import a collection by itself.

## Install and connect

1. Install Prismedia from the [App Store](https://apps.apple.com/us/app/prismedia/id6792944211) on your iPhone, iPad, or Apple TV. All three use the same listing; check its compatibility section for device and OS requirements.
2. Open the app and enter the address you use to reach your Prismedia server, including the port if needed. For a local server, that might be `http://media-server.local:8008`.
3. Choose **Continue**, then sign in with your Prismedia username and password.
4. Open a library or resume an item. The media available to you follows your account's library access.

Use a server address that the device can reach. `localhost` on an iPhone means that iPhone, not the computer running Prismedia. Allow local network access when the operating system asks and your server is on that network.

## Away from home

A LAN address only works while the device can reach your home network. Use your existing private network connection, or an appropriately configured HTTPS endpoint. See [Reverse Proxy](../deployment/reverse-proxy.md) for server configuration and [Authentication](../deployment/authentication.md) for accounts and access.

The server must be running and reachable for server-backed browsing and streaming. Installing the native app does not change your network setup.

<DocScreenshot src="/img/showcase/tvos-movies-live.webp" alt="The native Apple TV app browsing a movie library after connecting to a server." width={3840} height={2160} caption="A connected Apple TV app browsing the server&#x27;s Movies library." />

## What to try first

- [Read and listen to the same book](./read-and-listen.md), with chapter mapping and combined continuation.
- [Adjust native reader settings](./reader-settings.md), including profiles, page flow, and paragraph focus.
- [Play music and open the queue](./music-player.md) while browsing.
- [Request media](./requests.md) when your account has request permission.

## Back up photos from iPhone or iPad

Open **Photos → Timeline** and tap **Photo Backup** above the photos. Use the × to dismiss the setup suggestion for your account on this device. You can still open backup from the Photos toolbar or **Account**. Once you turn on backup, its status appears on the Timeline. You need an administrator account or permission to create libraries, plus a writable library that scans images.

1. Choose a library and a new or existing folder.
2. Choose whether to include videos and the motion portion of Live Photos. Cellular data is off by default.
3. Tap **Turn On Backup** and choose which photos Prismedia may read. With limited access, the backup covers only the photos you select.

Return to **Timeline** to check progress or see why a transfer stopped. The backup belongs to this device, server and account. Signing out stops it. Turning off backup leaves the copies already on the server in place.

## Connection troubleshooting

| Problem | Check |
| --- | --- |
| The server cannot be reached | Open the same address in the device's browser. Check Wi-Fi, port, local network permission, and whether the server is running. |
| The web app works on the server computer only | Use its reachable hostname or network address instead of `localhost`. |
| HTTPS fails | Check the certificate, hostname, and reverse proxy. The native client also needs a valid connection to the API and media routes. |
| Sign-in fails | Use your Prismedia account, rather than your Apple or GitHub credentials. Check [password recovery](../deployment/authentication.md). |
| A library or request action is absent | Ask the server administrator to check the account's library access and request permission. |
| A feature differs between devices | Check the installed native app and server versions, and check the App Store for an app update. |
