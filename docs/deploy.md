# Deploy to Google Cloud (free)

This puts Tour Guide on the internet, so it works anywhere, not only on your home Wi-Fi.

```
Phone ── https://your-name.duckdns.org ──► Google Cloud server (Ubuntu + Docker)
                                             └─ Caddy (HTTPS) ─┬─ /     the app
                                                               └─ /api  the API ── MySQL

GitHub ── builds the app's images on every merge to main ──► ghcr.io ──► the server downloads them
```

| Piece | What it is | Cost |
|---|---|---|
| Google Cloud "Free Tier" | One small Linux server (e2-micro, 1 GB of memory) that is always on | €0 inside the free limits |
| GitHub Actions + ghcr.io | Builds the app and keeps the images ([images.yml](../.github/workflows/images.yml)) | €0 for a public repository |
| DuckDNS | Your address, like `your-name.duckdns.org` | €0 |
| Caddy + Let's Encrypt | HTTPS, renewed by itself | €0 |
| Gemini free tier | Stories and voice | €0 (a free key can't be charged) |

**Why GitHub builds the app:** the free server has only 1 GB of memory. Building .NET and Angular needs more,
so GitHub builds the images and the server only downloads and runs them. MySQL is also set up to use little
memory ([compose.prod.yaml](../compose.prod.yaml)): the whole app uses about 250 MB.

You need about one hour the first time. Commands in **bash** run on the server.

---

## 1. The app's images are public (nothing to do)

GitHub builds the images when a change is merged into `main`. The server downloads them without logging in,
so they must be **public**. They are, because this repository is public (checked on 2027-01-01). They contain
only the app's code; the secrets (passwords, Gemini key) are never in an image: they stay in the server's
`.env` (step 7).

If `docker compose pull` ever says `denied` or `unauthorized`: GitHub → your profile picture → **Your
profile** → **Packages** → the package (`tour-guide-api` or `tour-guide-web`) → **Package settings** (bottom
right) → **Change visibility** → **Public**.

## 2. Google Cloud account and a budget alert

1. Sign up at <https://cloud.google.com/free> with your Google account. Google asks for a card to check that
   you're a real person.
2. **Upgrade to a paid account right away:** the banner **Activate full account** (or **Billing** →
   **Overview** → **Upgrade**). This sounds scary but it's important: when the 90-day trial ends, Google
   **stops and later deletes** the servers of accounts that didn't upgrade. After the upgrade you still pay
   **€0** inside the free limits, and you keep the trial credit.
3. **Budget alert**, so Google emails you if anything ever costs money: menu ☰ → **Billing** → **Budgets &
   alerts** → **Create budget**. Name: `tourguide`. Amount: **Specified amount**, **1**. Keep the alert
   thresholds (50 %, 90 %, 100 %) and **Email alerts to billing admins**. Click **Finish**.

> **Stay inside the free limits.** Free means: **one `e2-micro` server** in **`us-east1`, `us-central1` or
> `us-west1`**, up to **30 GB of *standard* disk**, and **1 GB of data sent per month** (about 4,000 story
> recordings; the map comes from OpenFreeMap, not from your server). Another machine type, region or disk type
> costs money.

## 3. Create the server

Menu ☰ → **Compute Engine** → **VM instances** (the first time, click **Enable** and wait a minute) →
**Create instance**. Go through the sections on the left:

| Section | Setting | Value |
|---|---|---|
| Machine configuration | Name | `tourguide` |
| | Region | **`us-east1` (South Carolina)**: of the free regions, the closest to Europe |
| | Zone | Any |
| | Series / Machine type | **E2** → **`e2-micro`** |
| OS and storage | **Change** → Operating system | **Ubuntu** |
| | Version | **Ubuntu 24.04 LTS** (x86/64; not "Minimal") |
| | **Boot disk type** | **Standard persistent disk**, ⚠️ not the default *Balanced* one, which costs money |
| | Size | **30 GB** |
| Data protection | Backups | **No backups** (snapshots cost money; step "Back up" below is free) |
| Networking | Firewall | ✅ **Allow HTTP traffic** and ✅ **Allow HTTPS traffic** |
| Observability | Ops Agent | ☐ off, if you see it (it uses memory) |

The price on the right (about $7 a month) **doesn't subtract the free tier**: that's normal. Click
**Create**. After a minute the server shows a green tick.

Don't open other ports: MySQL and the API are reachable only through Caddy.

## 4. Connect to the server

In the list of VM instances, click **SSH** next to `tourguide`. A terminal opens in your browser, already
logged in (no password or key to manage). Paste with **Ctrl+V** (allow the clipboard the first time).

## 5. Swap and Docker

**Swap** is spare memory on the disk: with only 1 GB, it keeps the server alive during short peaks.

```bash
sudo fallocate -l 2G /swapfile
sudo chmod 600 /swapfile
sudo mkswap /swapfile
sudo swapon /swapfile
echo '/swapfile none swap sw 0 0' | sudo tee -a /etc/fstab   # keep it after a restart
free -h                                                       # "Swap: 2.0Gi"

# Install without questions: no blue windows asking which services to restart or which settings to keep.
export DEBIAN_FRONTEND=noninteractive NEEDRESTART_MODE=a
sudo -E apt-get update
sudo -E apt-get -y upgrade            # the security updates published since Google made the Ubuntu image
sudo -E apt-get install -y docker.io docker-compose-v2 git
sudo usermod -aG docker $USER
sudo reboot
```

`reboot` restarts the server, so the updates (maybe a new kernel) take effect and your user can use Docker.
The SSH window disconnects: wait a minute and click **SSH** again. After this, Ubuntu installs security
updates by itself every day.

## 6. Your DuckDNS address

At <https://www.duckdns.org>, log in and create your name (for example `your-name`). Copy your **token** (at
the top of the page). The server tells DuckDNS its own address every 5 minutes, so the name keeps working even
if Google gives the server a new IP (that happens only when you stop and start it).

```bash
nano ~/duckdns.sh
```

Paste this line, with your name and token, then save with **Ctrl+O**, Enter, and close with **Ctrl+X**:

```bash
curl -fsS "https://www.duckdns.org/update?domains=your-name&token=your-token"
```

```bash
chmod 700 ~/duckdns.sh
~/duckdns.sh                                                          # prints OK
(crontab -l 2>/dev/null; echo "*/5 * * * * $HOME/duckdns.sh >/dev/null 2>&1") | crontab -
```

On the DuckDNS page, your name now shows the server's IP.

## 7. Download the app and write the secrets

```bash
git clone https://github.com/Victoria23-1998/tour-guide-app.git
cd tour-guide-app
cp .env.production.example .env
chmod 600 .env

# Two new random passwords, to copy into .env:
openssl rand -hex 24
openssl rand -hex 24

nano .env
```

In the editor fill in `DOMAIN` (for example `your-name.duckdns.org`), the two passwords and your
`GEMINI_API_KEY`. Leave `COMPOSE_FILE` as it is: it makes every `docker compose` command below use the
production setup. Save with **Ctrl+O**, Enter, and close with **Ctrl+X**. The key stays only in this file on
the server: it is never in GitHub or in a chat.

## 8. Start everything

```bash
docker compose pull
docker compose up -d --no-build
```

`pull` downloads the images (a few minutes the first time). `--no-build` makes sure the small server never
tries to build them itself. Then:

```bash
docker compose ps          # mysql, api and web should be "running" (mysql "healthy")
docker compose logs web    # Caddy: look for "certificate obtained successfully"
```

Open `https://your-name.duckdns.org` on your phone, **with Wi-Fi off**. Allow location, and add it to the
home screen (Safari: Share → Add to Home Screen; Chrome: ⋮ → Install app). 🎉

---

## Later

**Update** to the newest version: merge the pull request on GitHub, wait until the **Images** workflow is
green (the **Actions** tab, about 5 minutes; `latest` moves only when both images are ready), then on the
server:

```bash
cd ~/tour-guide-app
git pull
docker compose pull
docker compose up -d --no-build
docker image prune -f      # delete the old images, so the disk doesn't fill up
```

**Go back to an older version** if an update breaks something: on GitHub → **Commits**, copy the full SHA of
the last good commit on `main` (the copy button). On the server, add it to `.env`:

```bash
cd ~/tour-guide-app
nano .env                          # add a line: IMAGE_TAG=<the SHA>
docker compose pull
docker compose up -d --no-build
```

That runs exactly the images built from that commit. To return to the newest version later, delete the
`IMAGE_TAG` line and run `pull` and `up` again. (The database isn't rolled back: a newer version's migrations
stay, so go back only a short way.)

**Back up** the database (places, stories, recordings):

```bash
cd ~/tour-guide-app
# -T: no terminal, so the binary recordings stay intact. --single-transaction: the app keeps working meanwhile.
docker compose exec -T mysql sh -c 'mysqldump --single-transaction --hex-blob -uroot -p"$MYSQL_ROOT_PASSWORD" tourguide' > backup.sql
gzip -f backup.sql
realpath backup.sql.gz
```

To copy it to your PC: in the SSH window, **⚙ (or the ⋮ menu)** → **Download file** → paste the path that
`realpath` printed.

**Logs and memory** when something is wrong:

```bash
docker compose logs -f api
docker compose logs -f web
free -h                          # memory and swap
docker stats --no-stream         # memory per container
```

## Problems

| What you see | Usual cause |
|---|---|
| `docker compose pull`: `denied` or `unauthorized` | The images are still private (step 1), or GitHub hasn't built them yet (the **Actions** tab) |
| The browser can't connect at all | **Allow HTTP/HTTPS traffic** wasn't ticked: VM instance → **Edit** → Networking → tick both → **Save** |
| Caddy logs say the certificate failed | DuckDNS doesn't point to this server (step 6: does `~/duckdns.sh` print OK?), or port 80 is closed |
| `permission denied ... docker.sock` | The server didn't restart after step 5: run `sudo reboot` and reconnect |
| `docker compose pull`: `manifest unknown` | `IMAGE_TAG` in `.env` isn't a full commit SHA from `main` |
| `Set GEMINI_API_KEY in .env` | `.env` is missing or a value is empty (step 7) |
| `no configuration file provided` | You're not in `~/tour-guide-app`, or `COMPOSE_FILE` is missing from `.env` |
| Stories are the Wikipedia text | The Gemini key is wrong, or its free daily limit is used up: see `logs api` |
| The map works but "Location is turned off" | Open the `https://` address; phones share location only over HTTPS |
| The budget email says something costs money | Check the disk type (**Standard**), the region (`us-…`) and that there's only one `e2-micro` |
