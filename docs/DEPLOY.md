# SmartDesk on a free cloud

The app at an address of its own that works from anywhere, any time, without a laptop running:
one container on [Render](https://render.com)'s free plan, its PostgreSQL on
[Neon](https://neon.tech)'s free plan, both without a credit card. Why it's built this way is in
ADR-0068 ([DECISIONS.md](DECISIONS.md)).

[![Deploy to Render](https://render.com/images/deploy-to-render-button.svg)](https://render.com/deploy?repo=https://github.com/emirkanktk/SMARTDESK-)

## What you get

- `https://<name>.onrender.com`: the app, its API and SignalR on one address, over HTTPS.
- A demo office in it from the first start: three floors with their plans, people, rooms and
  desks, and six weeks of bookings around that day (ADR-0047). Its people have passwords nobody
  knows, so nobody signs in as them.
- Your own Admin account, made on the first start from the values you give Render.
- `robots.txt`, `sitemap.xml` and a page description, for search engines.

And what a free plan leaves out:

- The instance sleeps after 15 minutes without a visit; the next visit waits about a minute while
  it starts. Reminders, releasing bookings nobody checked in to, and notifications run only
  while it's awake.
- No email (`Email__Enabled=false`): "Forgot password" sends nothing. An Admin gives a temporary
  password from **Admin** > **Users** instead.
- No notifications on phones until VAPID keys are set (see "Notifications" below), and no
  booking assistant unless its key is.

## 1. The database: Neon

1. Sign up at [neon.tech](https://neon.tech) with Google or GitHub.
2. Create a project: any name, PostgreSQL 17, region **AWS Europe Central 1 (Frankfurt)**, next to
   Render's Frankfurt.
3. On the project's dashboard, **Connect**: turn **Connection pooling** off, and copy the
   connection string. It looks like
   `postgresql://neondb_owner:...@ep-...eu-central-1.aws.neon.tech/neondb?sslmode=require&channel_binding=require`.
   The app reads it as it is.

The database stays empty: the app makes its tables on its first start.

## 2. The app: Render

1. Sign up at [render.com](https://render.com) with Google or GitHub.
2. Open the **Deploy to Render** link above. Render reads [render.yaml](../render.yaml) from the
   repository and asks for:

   | Setting | What to give |
   |---|---|
   | `ConnectionStrings__DefaultConnection` | Neon's connection string from step 1 |
   | `BootstrapAdmin__Email` | your email: your Admin account's |
   | `BootstrapAdmin__Password` | a new password for it, 8 characters at least, with a digit, a capital, a small letter and a symbol |
   | `BootstrapAdmin__FirstName`, `BootstrapAdmin__LastName` | your name |

   Everything else is in `render.yaml`: Production, the signing key (Render makes one), email
   off, the demo office, migrations on startup, and Render's proxy believed for the client's
   address.
3. **Apply**. The first build takes 10-15 minutes: the frontend's and the API's builds both run
   in Render's builder. Then the address is on the service's page.
4. Open it and sign in with the email and password you gave. Change the password under
   **Profile** if you like; `BootstrapAdmin__Password` is only read when the account is made, so
   it can be deleted from the service's **Environment** afterwards.

## 3. Search engines: Google

1. [Google Search Console](https://search.google.com/search-console): **Add property**, **URL
   prefix**, and the app's address.
2. Verify with **HTML file**: Google offers a file such as `google1a2b3c4d5e6f.html`. Don't
   download it; copy its name, and on Render, in the service's **Environment**, add
   `Seo__GoogleSiteVerification` with that name. Render starts the app again with it; then
   **Verify** in Search Console.
3. **Sitemaps**: submit `sitemap.xml`.

Indexing takes from a few days to a few weeks. The app's own name and description bring it up;
other products are called SmartDesk too, so a search for the name alone may not.

## Updating

Render builds again on **Manual Deploy** > **Deploy latest commit**; with the repository
connected to your Render account, on every push to `main` by itself. Migrations run on startup.

## Notifications

Push notifications (ADR-0056) need a key pair of the server's own. Make one on any machine with
the .NET SDK:

```bash
dotnet run --project src/SmartDesk.API -- --vapid-keys
```

and add its values on Render as `WebPush__PublicKey`, `WebPush__PrivateKey` and
`WebPush__Subject` (`mailto:` and your address). Keep the pair: a new one cuts off every phone
that turned notifications on.

## The log's MediatR line

MediatR, which carries each request to its handler, asks for a license key in production and
says so in the log at every start. It works the same without one. Individuals and small
companies get a free Community key from [Lucky Penny Software](https://luckypennysoftware.com);
it goes in Render's **Environment** as `MediatR__LicenseKey`.

## Running the cloud image locally

CI's "Cloud image" job builds the image and checks it with a script that starts it as Render
would, against an empty PostgreSQL in Docker, at `http://localhost:8099`:

```bash
docker build -f deploy/Dockerfile -t smartdesk-cloud .
bash deploy/check-cloud-image.sh smartdesk-cloud
```

Or by hand:

```bash
docker build -f deploy/Dockerfile -t smartdesk-cloud .
docker network create smartdesk-cloud
docker run -d --name smartdesk-cloud-db --network smartdesk-cloud \
  -e POSTGRES_USER=app -e POSTGRES_PASSWORD=app -e POSTGRES_DB=smartdesk postgres:17-alpine
docker run -d --name smartdesk-cloud-app --network smartdesk-cloud -p 8099:8080 \
  -e ASPNETCORE_ENVIRONMENT=Production -e DOTNET_gcServer=0 \
  -e ConnectionStrings__DefaultConnection="postgresql://app:app@smartdesk-cloud-db:5432/smartdesk?sslmode=disable" \
  -e Jwt__Key="$(openssl rand -base64 48)" -e App__FrontendUrl=http://localhost:8099 \
  -e BootstrapAdmin__Email=you@example.com -e BootstrapAdmin__Password='Change-me-1' \
  -e Database__MigrateOnStartup=true -e DemoData__SeedOnStartup=true -e Email__Enabled=false \
  smartdesk-cloud
```

Then open `http://localhost:8099`.
