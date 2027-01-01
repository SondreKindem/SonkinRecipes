# Sonkin Recipes

A self-hosted home for your recipes. One household shares one collection, and a recipe can be anything from a full list of ingredients and steps to a single sentence.

You can add, edit, read, search and tag recipes in the browser, and import them from websites, photos, screenshots and text. You can also put dishes together into menus and plan your weeks, alone or together. The ingredients of a recipe, a menu or a whole week can go on a shopping list, where you leave out what you already have. It needs a browser from the middle of 2025 or newer. There is an Android app that connects to your server.

![The recipe list on a computer, with each dish on a round plate](docs/screenshots/recipes.webp)

<p align="center">
  <img src="docs/screenshots/recipe.webp" width="32%" alt="A recipe on a phone">
  <img src="docs/screenshots/import.webp" width="32%" alt="Checking a recipe that was read from a picture, with each line shown beside its part of the picture">
  <img src="docs/screenshots/week.webp" width="32%" alt="A week of planned lunches and dinners">
</p>

## Run it

You need Docker. Make a folder for the server, and run this in it:

```sh
curl -fLO https://raw.githubusercontent.com/SondreKindem/SonkinRecipes/main/compose.yaml
docker compose up -d
docker compose logs recipes
```

This downloads the finished image of the latest release, for ordinary PCs and for 64-bit ARM such as a Raspberry Pi.

The log shows a **setup code**. Open <http://localhost:8080>, enter the code and create the first admin. The code changes each time the server restarts, until there is an admin.

To update to the latest release, run this in the same folder:

```sh
docker compose pull
docker compose up -d
```

To stay on one version, change `latest` in `compose.yaml` to its number, such as `0.5.0`.

To call the website something else than Sonkin Recipes, change **Name of the website** in **Settings**. The Android app shows the name too, but is always called Recipes in the phone's list of apps.

### On Proxmox

This makes a Debian 13 container (LXC) and installs the latest release in it. Run it in the shell of your Proxmox server:

```sh
bash -c "$(curl -fsSL https://raw.githubusercontent.com/SondreKindem/SonkinRecipes/main/proxmox/sonkin-recipes.sh)"
```

It shows the settings first and lets you change them: 2 cores, 4 GB of memory, 10 GB of disk and an address from DHCP. That is enough for everything except the large AI model, which needs 8 GB of memory. At the end it prints the address and the setup code.

To update, open the container's console in Proxmox and type `update`. If the new version does not start, the old one is put back along with the database from before the update. The script only updates Sonkin Recipes. Debian itself is updated with `apt update && apt upgrade`.

The console does not ask for a password, so anyone who can open it in Proxmox has full access to the container. Run `passwd` and remove `/etc/systemd/system/container-getty@1.service.d` to change that.

The recipes are in `/var/lib/sonkin-recipes`, and the [settings](#settings-for-the-container) go in `/etc/sonkin-recipes.env`. For the log, run `journalctl -u sonkin-recipes`.

## Import recipes

**Add recipe** takes a link, pictures of one recipe, or pasted text. What was read opens as a draft, so you can check it before saving. Pictures can be cropped first, which keeps the rest of the page out. Lines from a picture are shown beside that part of the picture, and amounts that were hard to read are marked. The original is kept with the recipe.

The server opens links itself and only connects to addresses on the public internet. Some websites block this. For those:

- In the Android app, press **Open the page** when a link could not be read. The page opens inside the app, and **Import this page** reads what you see.
- On a computer, drag **Import to Sonkin Recipes**, or whatever your website is called, from the Add recipe screen to your bookmarks bar, and click it when you have a recipe open. It only sends the page to your own server.
- Anywhere, copy all of the page and paste it where the app says that it could not be read. A screenshot also works.

An admin chooses in **Settings** how pictures are read:

| Choice | Where pictures go | What it needs |
| --- | --- | --- |
| Text recognition (default) | They stay on the server | About 500 MB of memory for a few seconds per picture. Reads printed text. |
| AI model inside this server | They stay on the server | 650 MB of disk, and about 2 GB of free memory while it reads. One picture takes about a minute on four ordinary processor cores. |
| AI service of your own | To the address you enter | [Ollama](https://ollama.com), llama.cpp or similar, with a model that can see pictures |
| AI service online | To the service you choose | An address and a key for an OpenAI-style API |
| Off | They stay on the server | Nothing. You type the recipe with the picture beside you. |

The text recognition can also run on the device in your hand. In browsers it is off until you tick **Let browsers do the text recognition**. Each browser then downloads about 10 MB the first time, and hands the picture to the server if it cannot read it itself. The finished text and the picture are still kept on your server.

The AI model inside this server reads photos of books much better than the text recognition. The server downloads it from [Hugging Face](https://huggingface.co) once you choose it, runs it with [llama.cpp](https://github.com/ggml-org/llama.cpp), and stops it when it has been idle for five minutes. It is [LightOnOCR-3](https://huggingface.co/lightonai/LightOnOCR-3-0.8B), which comes in two sizes. The large one downloads 3.1 GB, needs about 7 GB of memory, and is only a little more exact. The model only copies the text, and the server sorts it into ingredients and steps, so it does not help with web pages.

For Ollama, the address looks like `http://192.168.1.20:11434/v1`. Give the model a context of at least 8192 tokens, for example with `OLLAMA_CONTEXT_LENGTH=8192`, since pictures take up a lot of it. Without a graphics card, one picture can take many minutes. If the AI model fails, the text recognition is used instead.

## Find recipes with tags

A tag can be any words, such as "chicken", "slow cooker" or "Italian". Add them when you edit a recipe or check an import. The tags you already use are suggested while you type, but you never have to pick from a list.

Websites often bring some tags along. More are suggested from the words of the recipe, in Norwegian and English: the meat, the equipment and the country. "Kyllingfilet" suggests "Chicken", or "Kylling" if that is the tag you use. Press the ones that fit and leave the rest. Some guesses will be wrong, so none are added on their own.

Choose several tags above the recipes to see only the ones that have all of them. **More tags** shows every tag. Press a tag on a recipe to find others like it. The search box looks in tags too, also when you plan a week.

## Choose metric or US units

**Units** beside a recipe's ingredients shows the amounts in metric or US units, along with the oven temperatures in the steps. The browser or phone remembers the choice. To change only one ingredient, press its amount, for example to turn teaspoons into ml.

The recipe is saved as it was written, so you can always go back. Amounts are rounded to what is practical in a kitchen, and what cannot be read for certain stays as it is. A cup counts as 240 ml, as in American recipes. Cups become ml, dl or l and never grams, because the weight depends on the food.

## Star your favourites

Press the star on a recipe to mark it. Starred recipes come first in the list, in searches, and when you choose a dish for a week or menu. Your stars are your own, so nobody else's list changes.

## Connect Pocket ID

The server works with any login provider that supports OpenID Connect. [Pocket ID](https://github.com/pocket-id/pocket-id) is the one it is tested with.

1. Sign in as the admin and open **Settings**.
2. Fill in **Address of this server**. The page then shows a callback URL that ends in `/signin-oidc`.
3. In Pocket ID, add an OIDC client with that callback URL. Leave it as a confidential client, and turn PKCE on if you like.
4. Copy the client ID and secret into **Settings**, along with Pocket ID's address, and save.

Everyone the provider lets in gets an account the first time they sign in. Two optional settings use the provider's groups:

- **Only let in this group** turns everyone else away. Set this if your provider is open to people outside your household.
- **Admins are in this group** decides who can change the settings here.

### Turn off password sign-in

Password sign-in stays on after you connect a provider, as a way in if the provider is down. It has no second step, so the admin account is only as safe as its password. Once Pocket ID works, it is best to turn passwords off:

1. In Pocket ID, put yourself in a group for admins.
2. Enter that group under **Admins are in this group** in **Settings**, and save. Without it, your Pocket ID account does not become an admin.
3. Under **Settings**, sign out any phones that were connected with the password account. Then sign out of that account in every browser that uses it. Turning passwords off does not do this for you: a browser stays signed in until it has gone unused for 30 days, and a phone for 90.
4. Sign in through Pocket ID, untick **Allow signing in with a password**, and save. The server only accepts this from an admin who signed in through the provider, so you cannot lock yourself out by accident.

The server then refuses passwords. Keep the first admin's password somewhere safe, such as a password manager, because you need it if the provider breaks. To get back in, set `ForcePasswordSignIn=true` in the [settings for the container](#settings-for-the-container) and restart the server. Remove it again when the provider works.

If you keep password sign-in on, use a long password that you use nowhere else, and [use HTTPS](#use-https). The server allows 10 attempts a minute from each address. Behind a reverse proxy everyone counts as one address, so they share that limit.

## Plan your weeks

**Week** has a place for lunch and dinner on every day. Choose a place to put a recipe, a menu or just a few words in it, such as "Leftovers". Dishes that have no day yet can wait under **Any day this week**. Choose something in the plan to move it, change how many you cook for, or add more to the same meal. A recipe opened from the plan shows the amounts for that many people.

A **menu** is the dishes for one meal, such as a starter, a main and a dessert. It goes into the week as one thing, and you can use it again.

Your weeks are your own, and nobody else can see them until you add them. Press **Share** to choose who plans with you. They can see and change all of your weeks, and you can plan at the same time. They get a button that switches between their own weeks and yours, and can leave again whenever they like. Recipes and menus are still shared by the whole household.

Before weeks were personal, everyone had one plan together. When the server is updated, each account gets its own copy of that plan.

If a recipe or menu is deleted, its name stays in the plans it was used in.

## Use the Android app

The app shows the recipes on your server, and other apps can share links, photos and screenshots to it. It needs Android 7 or newer and a connection to the server. Open your server in the phone's browser and press **Download the app** under **Settings**, or get `sonkin-recipes.apk` from the [latest release](https://github.com/SondreKindem/SonkinRecipes/releases/latest). Then open the file on your phone. You can also [build it](#build-the-android-app) yourself.

1. Type the server's address in the app. You can also press **Connect a phone** under **Settings** on a computer, and point the phone's camera at the code.
2. Press **Sign in with the browser**. You sign in on your own server the way you always do, with Pocket ID or a password, and then let the app in.

Each phone has a sign-in of its own. You can see your phones under **Settings** and sign one out if you lose it. A phone that has not been used for 90 days has to sign in again.

To update the app, open **Settings** in it and press **Check for updates**. It downloads the latest release from GitHub, and Android asks before installing it. The first time, Android also asks you to allow installing apps from Recipes. The app only contacts GitHub when you press the button.

The app reads the text in photos on the phone itself, unless you have chosen an AI model for that. If the phone cannot do it, the server does.

## Use HTTPS

Put a reverse proxy such as Caddy, Traefik or nginx in front of port 8080. It has to pass on the original host name. Caddy and Traefik do this on their own, and nginx needs `proxy_set_header Host $host;`. nginx also refuses uploads above 1 MB until you set `client_max_body_size 160m;`. Then set **Address of this server** to the `https://` address.

## Settings for the container

| Variable | What it does |
| --- | --- |
| `DataPath` | Folder for all data. `/data` in the container. |
| `SetupCode` | Sets the setup code yourself, instead of reading it from the log. |
| `LlamaServerPath` | Where the `llama-server` program is, for the AI model inside this server. The image and the release packages have it. Without those, a `llama-server` on the `PATH` is found too. |
| `ForcePasswordSignIn` | `true` allows password sign-in whatever the settings page says. |

## Back up

Everything is in the `/data` folder, or `/var/lib/sonkin-recipes` if you used the Proxmox script. A Proxmox backup of the container includes it. The folder holds the database, the pictures, and the keys that protect sign-ins, the client secret and the AI key. The `models` folder in it can be left out, because AI models are downloaded again. Stop the container before copying it, and keep the copy private. Keep the folder on a local disk, because the database does not work reliably on a network share.

If you use a folder of your own instead of the Docker volume, the container's user (id 1654) must be able to write to it.

## Develop

You need the .NET 11 SDK.

```sh
dotnet run --project src/SonkinRecipes.Server   # http://localhost:8080
dotnet test
```

To run your own changes in Docker, build the image and start it at <http://localhost:8080>, with its own data in the volume `recipes-dev`:

```sh
docker build -t sonkin-recipes-dev .
docker run --rm -p 8080:8080 -v recipes-dev:/data sonkin-recipes-dev
```

| Folder | What is in it |
| --- | --- |
| `src/SonkinRecipes.Core` | The formats for recipes, menus and weeks, their rules, and finding ingredients, amounts and steps in text |
| `src/SonkinRecipes.Reading` | Text recognition in pictures, for the server and the Android app |
| `src/SonkinRecipes.UI` | All screens, in Blazor, kept separate so the Android app can use them too |
| `src/SonkinRecipes.App` | The Android app, which shows those screens and adds sharing, the camera and sign-in through the browser |
| `src/SonkinRecipes.Web` | Runs the screens in the browser, and has the browser's own text recognition |
| `src/SonkinRecipes.Server` | The API, sign-in, imports, and SQLite storage |

After changing a table in `Data/AppDb.cs`, add a migration:

```sh
dotnet ef migrations add NameOfTheChange -p src/SonkinRecipes.Server -o Data/Migrations
```

### Build the Android app

The app is not part of the solution file, so nobody needs the Android tools to work on the server. For the app you also need JDK 21 and the Android SDK:

```sh
dotnet workload install maui-android
dotnet build src/SonkinRecipes.App -t:InstallAndroidDependencies -p:AcceptAndroidSDKLicenses=true \
  -p:AndroidSdkDirectory=$HOME/android-sdk -p:JavaSdkDirectory=$HOME/android-jdk
dotnet publish src/SonkinRecipes.App -c Release -p:AndroidSdkDirectory=$HOME/android-sdk -p:JavaSdkDirectory=$HOME/android-jdk
```

The file to install ends in `-Signed.apk`, under `src/SonkinRecipes.App/bin/Release/net11.0-android/publish`. It is signed with a key that was made on your computer. Android only installs an update that is signed with the same key. An app you built yourself can therefore not update itself to a release from GitHub, and you should [use a key of your own](https://learn.microsoft.com/dotnet/maui/android/deployment/publish-cli) if you build on more than one computer. Release files are for arm64 phones. Add `-p:ForEmulator=true` to run one on an emulator too.

### Make a release

Push a tag that starts with `v`:

```sh
git tag v0.3.0
git push origin v0.3.0
```

GitHub then tests and builds everything, and makes a [release](https://github.com/SondreKindem/SonkinRecipes/releases) with the Android app and the server for `linux-x64` and `linux-arm64`. The server packages have .NET and `llama-server` in them. They need Debian 13 or something as new, with `libgomp1`, `libicu` and `libssl` installed. The Docker image goes to `ghcr.io/sondrekindem/sonkinrecipes`. A tag with a suffix, such as `v0.3.0-rc.1`, makes a pre-release, which does not count as the latest version.

The app gets its version from the tag. Give each release a higher number than the one before, since Android refuses to go back.

The app is signed with a key that only the repository's secrets have. Before the first release, add these two under **Settings > Secrets and variables > Actions**:

| Secret | What it is |
| --- | --- |
| `ANDROID_KEYSTORE` | The keystore file as text, from `base64 -w0 sonkin-recipes.keystore` |
| `ANDROID_KEYSTORE_PASSWORD` | Its password. The key inside is called `sonkinrecipes` and has the same password. |

The font, Jost, is included under the SIL Open Font License. The text recognition models come from PaddleOCR under the Apache License 2.0. ONNX Runtime Web is included under the MIT License. See [Models](src/SonkinRecipes.Reading/Models/README.md).
