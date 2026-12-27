# Sonkin Recipes

A self-hosted home for your recipes. One household shares one collection, and a recipe can be anything from a full list of ingredients and steps to a single sentence.

This is the first working version. You can add, edit, read, search and tag recipes in the browser. Importing from websites and photos, the Android app, menus and week plans come next.

## Run it

You need Docker.

```sh
git clone https://github.com/SondreKindem/SonkinRecipes.git
cd SonkinRecipes
docker compose up -d --build
docker compose logs recipes
```

The log shows a **setup code**. Open <http://localhost:8080>, enter the code and create the first admin. The code changes each time the server restarts, until there is an admin.

## Connect Pocket ID

The server works with any login provider that supports OpenID Connect. [Pocket ID](https://github.com/pocket-id/pocket-id) is the one it is tested with.

1. Sign in as the admin and open **Settings**.
2. Fill in **Address of this server**. The page then shows a callback URL that ends in `/signin-oidc`.
3. In Pocket ID, add an OIDC client with that callback URL. Leave it as a confidential client, and turn PKCE on if you like.
4. Copy the client ID and secret into **Settings**, along with Pocket ID's address, and save.

Everyone the provider lets in gets an account the first time they sign in. Two optional settings use the provider's groups:

- **Only let in this group** turns everyone else away. Set this if your provider is open to people outside your household.
- **Admins are in this group** decides who can change the settings here.

Once you have signed in through the provider as an admin, you can turn password sign-in off. If the provider later breaks, start the server with `ForcePasswordSignIn=true` to get back in with the first admin's password.

## Use HTTPS

Put a reverse proxy such as Caddy, Traefik or nginx in front of port 8080. It has to pass on the original host name. Caddy and Traefik do this on their own, and nginx needs `proxy_set_header Host $host;`. Then set **Address of this server** to the `https://` address.

## Settings for the container

| Variable | What it does |
| --- | --- |
| `DataPath` | Folder for all data. `/data` in the container. |
| `SetupCode` | Sets the setup code yourself, instead of reading it from the log. |
| `ForcePasswordSignIn` | `true` allows password sign-in whatever the settings page says. |

## Back up

Everything is in the `/data` folder: the database, the pictures, and the keys that protect sign-ins and the client secret. Stop the container before copying it, and keep the copy private. Keep the folder on a local disk, because the database does not work reliably on a network share.

If you use a folder of your own instead of the Docker volume, the container's user (id 1654) must be able to write to it.

## Develop

You need the .NET 11 SDK.

```sh
dotnet run --project src/SonkinRecipes.Server   # http://localhost:8080
dotnet test
```

| Folder | What is in it |
| --- | --- |
| `src/SonkinRecipes.Core` | The recipe format, its rules, and reading amounts from ingredient lines |
| `src/SonkinRecipes.UI` | All screens, in Blazor, kept separate so the Android app can use them too |
| `src/SonkinRecipes.Web` | Runs the screens in the browser |
| `src/SonkinRecipes.Server` | The API, sign-in, and SQLite storage |

After changing a table in `Data/AppDb.cs`, add a migration:

```sh
dotnet ef migrations add NameOfTheChange -p src/SonkinRecipes.Server -o Data/Migrations
```

The fonts, Familjen Grotesk and Inter, are included under the SIL Open Font License.
