# Deploy to Oracle Cloud (free)

This puts Tour Guide on the internet, so it works anywhere, not only on your home Wi-Fi.

```
Phone ── https://your-name.duckdns.org ──► Oracle server (Ubuntu + Docker)
                                             └─ Caddy (HTTPS) ─┬─ /     the app
                                                               └─ /api  the API ── MySQL
```

| Piece | What it is | Cost |
|---|---|---|
| Oracle Cloud "Always Free" | A Linux server that is always on | €0 inside the free limits |
| DuckDNS | Your address, like `your-name.duckdns.org` | €0 |
| Caddy + Let's Encrypt | HTTPS, renewed by itself | €0 |
| Gemini free tier | Stories and voice | €0 (a free key can't be charged) |

You need about one hour the first time. Commands in **PowerShell** run on your PC; commands in **bash** run
on the server.

---

## 1. Oracle account and a budget alert

1. Sign up at <https://www.oracle.com/cloud/free/>. Oracle asks for a card only to check that you're a real
   person (it may hold about €1 for a few days).
2. Choose your **home region** carefully, for example **UK South (London)**: it can't be changed later, and
   the free server must be created there.
3. **Budget alert**, so Oracle emails you if anything ever costs money: menu → **Billing & Cost Management**
   → **Budgets** → **Create Budget**. Amount: **1**. Alert rule: **actual spend**, **100 %**, your email.

> **Stay inside the free limits.** The Always Free Ampere allowance is 2 OCPUs and 12 GB of memory in
> total. Since 2026 Oracle stops free servers that are bigger. We use 1 OCPU and 6 GB, which is plenty.

> **Idle servers.** Oracle's policy allows it to take back Always Free servers that are almost unused for
> 7 days. If you get an email about it, the usual fix is to upgrade the account to **Pay As You Go**. You
> still pay €0 inside the free limits, and the budget alert keeps watching.

## 2. An SSH key (on your PC)

The server has no password: you log in with a key that only your PC has.

```powershell
ssh-keygen -t ed25519 -f "$HOME\.ssh\oracle-tourguide"
```

Press Enter twice (no passphrase), or choose one. This creates `oracle-tourguide` (secret, never share it)
and `oracle-tourguide.pub` (the public part, for Oracle).

## 3. Create the server

Menu → **Compute** → **Instances** → **Create instance**:

| Setting | Value |
|---|---|
| Name | `tourguide` |
| Image | **Canonical Ubuntu 24.04** |
| Shape | **Ampere** → `VM.Standard.A1.Flex`, **1 OCPU**, **6 GB** memory. It must say **"Always Free-eligible"** |
| Networking | Create a new virtual cloud network and a **public subnet**; **Assign a public IPv4 address**: yes |
| SSH keys | **Upload public key files** → choose `oracle-tourguide.pub` from `C:\Users\<you>\.ssh` |
| Boot volume | Leave the default (Always Free includes up to 200 GB) |

Click **Create**. After a minute it shows **Running** and its **Public IP address**: write it down.

> **"Out of capacity"?** Free Ampere servers are popular. Try another *availability domain* on the same
> page, or try again later.

## 4. Open the web ports in Oracle's firewall

On the instance page → the **subnet** → its **Security List** → **Add Ingress Rules**. Add three rules, all
with **Source CIDR** `0.0.0.0/0`:

| IP protocol | Destination port | Why |
|---|---|---|
| TCP | 80 | Let's Encrypt checks the domain here; http:// redirects to https:// |
| TCP | 443 | The app (HTTPS) |
| UDP | 443 | HTTP/3 (optional, faster on phones) |

Port 22 (SSH) is already open. Don't open 3306 (MySQL) or 8080 (API): only Caddy is public.

## 5. Point your DuckDNS name to the server

At <https://www.duckdns.org>, paste the server's public IP in **current ip** next to your name and click
**update ip**. In a minute or two, `your-name.duckdns.org` leads to your server.

## 6. Connect to the server

```powershell
ssh -i "$HOME\.ssh\oracle-tourguide" ubuntu@YOUR-SERVER-IP
```

The first time, type `yes` to trust the server. You are now on the server: the prompt ends in `$`.

## 7. Install Docker and open the server's own firewall

```bash
sudo apt update && sudo apt -y upgrade
sudo apt install -y docker.io docker-compose-v2 docker-buildx git
sudo usermod -aG docker ubuntu

# Oracle's Ubuntu also blocks web ports in its own firewall (iptables), besides step 4.
sudo iptables -I INPUT 6 -m state --state NEW -p tcp --dport 80 -j ACCEPT
sudo iptables -I INPUT 6 -m state --state NEW -p tcp --dport 443 -j ACCEPT
sudo iptables -I INPUT 6 -m state --state NEW -p udp --dport 443 -j ACCEPT
sudo netfilter-persistent save

exit
```

`exit` closes the connection. Connect again (step 6), so your user can use Docker.

## 8. Download the app and write the secrets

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
`GEMINI_API_KEY`. Save with **Ctrl+O**, Enter, and close with **Ctrl+X**. The key stays only in this file on the
server: it is never in GitHub or in a chat.

## 9. Start everything

```bash
docker compose -f compose.prod.yaml up -d --build
```

The first time takes about 10–15 minutes (it builds the API and the app). Then:

```bash
docker compose -f compose.prod.yaml ps          # mysql, api and web should be "running"
docker compose -f compose.prod.yaml logs web    # Caddy: look for "certificate obtained successfully"
```

Open `https://your-name.duckdns.org` on your phone, **with Wi-Fi off**. Allow location, and add it to the
home screen (Safari: Share → Add to Home Screen; Chrome: ⋮ → Install app). 🎉

---

## Later

**Update** to the newest version on GitHub:

```bash
cd ~/tour-guide-app
git pull
docker compose -f compose.prod.yaml up -d --build
```

**Back up** the database (places, stories, recordings) and copy it to your PC:

```bash
cd ~/tour-guide-app
# -T: no terminal, so the binary recordings stay intact. --single-transaction: the app keeps working meanwhile.
docker compose -f compose.prod.yaml exec -T mysql sh -c 'mysqldump --single-transaction --hex-blob -uroot -p"$MYSQL_ROOT_PASSWORD" tourguide' > backup.sql
```

```powershell
scp -i "$HOME\.ssh\oracle-tourguide" ubuntu@YOUR-SERVER-IP:tour-guide-app/backup.sql .
```

**Logs** when something is wrong:

```bash
docker compose -f compose.prod.yaml logs -f api
docker compose -f compose.prod.yaml logs -f web
```

## Problems

| What you see | Usual cause |
|---|---|
| The browser can't connect at all | Port 80/443 closed: check step 4 **and** step 7 |
| Caddy logs say the certificate failed | DuckDNS doesn't point to this server yet (step 5), or port 80 is closed |
| `permission denied ... docker.sock` | You didn't reconnect after step 7 |
| `Set GEMINI_API_KEY in .env` | `.env` is missing or a value is empty (step 8) |
| Stories are the Wikipedia text | The Gemini key is wrong, or its free daily limit is used up: see `logs api` |
| The map works but "Location is turned off" | Open the `https://` address; phones share location only over HTTPS |
