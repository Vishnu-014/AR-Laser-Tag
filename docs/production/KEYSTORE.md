# Signing keystore (do this once, on your Mac)

The keystore is your app's permanent signature. Lose it and you cannot update the app. Never commit it (`.gitignore` already blocks `*.keystore` and `*.jks`). I cannot create it for you: the private key and passwords must only ever exist on your computer.

## 1. Create it (Terminal, in a folder OUTSIDE the repo, e.g. ~/keys)

```
mkdir -p ~/keys && cd ~/keys
keytool -genkeypair -v -keystore lasertag-upload.keystore -alias lasertag -keyalg RSA -keysize 2048 -validity 10000
```

It asks for a password (choose a strong one, write it down), your name, and country code `IN`. Press Enter to use the same password for the key.

## 2. Back it up

Copy `lasertag-upload.keystore` and the password to at least two safe places (password manager, private cloud, USB stick). Not the repo.

## 3. Tell Unity

Edit > Project Settings > Player > Android > Publishing Settings:
1. Tick **Custom Keystore**, click **Select**, pick `~/keys/lasertag-upload.keystore`, type the password.
2. Project Key > Alias: `lasertag`, type the key password.

(Do not commit the password; Unity keeps it on your machine only.)

## 4. Build

Menu **LaserTag > 7** (release settings), then **LaserTag > 8** (build). The build refuses to run if the package name or keystore is missing. Output: `Builds/ARLaserTag-1.0.0-<code>.aab`.

## 5. Play Console

Turn on **Play App Signing** when you first upload. Google keeps the final signing key and your keystore becomes the "upload key", so if you ever lose it Google can reset it.
