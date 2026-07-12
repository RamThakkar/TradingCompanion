# TradingCompanion — Complete Deployment Guide

## Live Instance: https://sanra.click

---

## Table of Contents

1. [Architecture Overview](#architecture-overview)
2. [Prerequisites](#prerequisites)
3. [AWS Setup (One-Time)](#aws-setup-one-time)
4. [EC2 Instance Setup](#ec2-instance-setup)
5. [Application Deployment](#application-deployment)
6. [Domain & SSL Configuration](#domain--ssl-configuration)
7. [Accessing Services](#accessing-services)
8. [Database Access](#database-access)
9. [GitHub Actions (Auto-Deploy)](#github-actions-auto-deploy)
10. [Maintenance & Operations](#maintenance--operations)
11. [Troubleshooting](#troubleshooting)
12. [Cost Breakdown](#cost-breakdown)

---

## Architecture Overview

```
Internet → Route 53 (sanra.click) → Elastic IP
                                        ↓
                                 EC2 (t3.medium, Mumbai)
                                        ↓
                                 Nginx (SSL + Reverse Proxy)
                                        ↓
                            Docker Compose (3 containers)
                            ├── tc-api        → .NET 10 API (:5000 → :8080 internal)
                            ├── tc-sqlserver   → SQL Server 2022 (:1433)
                            └── tc-redis       → Redis 7 (:6379)
```

---

## Prerequisites

| Requirement | Purpose |
|-------------|---------|
| AWS Account with credits | Hosting |
| Domain in Route 53 | DNS (e.g., sanra.click) |
| GitHub account | Code repository |
| Angel One SmartAPI account | Market data |
| SSH client (Terminal/PowerShell) | Server access |
| Azure Data Studio or SSMS (optional) | Database exploration |

---

## AWS Setup (One-Time)

### 1. Region Selection

- **Region:** Asia Pacific (Mumbai) — `ap-south-1`
- Why: Lowest latency to NSE/BSE servers in Mumbai

### 2. Launch EC2 Instance

1. AWS Console → EC2 → **Launch Instance**
2. Configuration:

| Setting | Value |
|---------|-------|
| Name | `TradingCompanion` |
| AMI | Ubuntu Server 24.04 LTS (64-bit x86) |
| Instance type | `t3.medium` (2 vCPU, 4 GB RAM) |
| Key pair | Create new → `tc-key` → RSA → .pem → **Download & save safely** |
| Storage | 30 GB gp3 |

3. Security Group rules:

| Type | Port | Source | Purpose |
|------|------|--------|---------|
| SSH | 22 | My IP | Admin access |
| HTTP | 80 | 0.0.0.0/0 | Web (redirects to HTTPS) |
| HTTPS | 443 | 0.0.0.0/0 | Secure web traffic |
| Custom TCP | 1433 | My IP | SQL Server (SSMS access) |

### 3. Allocate Elastic IP

1. EC2 → Elastic IPs → **Allocate**
2. Select the new IP → Actions → **Associate** → Choose your instance
3. **Note this IP** — it never changes (e.g., `13.205.40.239`)

### 4. Configure Route 53 DNS

1. Route 53 → Hosted zones → your domain
2. **Verify nameservers match:**
   - Hosted zone NS records must match the domain registration nameservers
   - If they don't: Registered domains → your domain → Edit name servers → paste hosted zone NS values
3. Create **A Record:**

| Field | Value |
|-------|-------|
| Record name | (leave blank for root domain) |
| Type | A |
| Value | Your Elastic IP |
| TTL | 300 |

4. Verify DNS (wait 2-5 minutes):
```bash
dig yourdomain.com +short
# Should show your Elastic IP
```

---

## EC2 Instance Setup

### SSH into EC2

**Windows (PowerShell):**
```powershell
ssh -i "C:\path\to\tc-key.pem" ubuntu@YOUR_ELASTIC_IP
```

If "permissions too open" error:
```powershell
icacls "C:\path\to\tc-key.pem" /inheritance:r /grant:r "%USERNAME%:R"
```

**Mac/Linux:**
```bash
chmod 400 ~/tc-key.pem
ssh -i ~/tc-key.pem ubuntu@YOUR_ELASTIC_IP
```

### Install Dependencies

```bash
# Update system
sudo apt-get update -y && sudo apt-get upgrade -y

# Install Docker
curl -fsSL https://get.docker.com | sudo sh
sudo usermod -aG docker ubuntu

# Install Nginx + Certbot + Git
sudo apt-get install -y git nginx certbot python3-certbot-nginx

# IMPORTANT: Log out and back in (for docker group)
exit
```

SSH back in:
```bash
ssh -i "C:\path\to\tc-key.pem" ubuntu@YOUR_ELASTIC_IP

# Verify Docker works without sudo
docker ps
```

### Clone Repository (Private Repo)

1. **Generate GitHub Personal Access Token:**
   - https://github.com/settings/tokens
   - Generate new token (classic)
   - Note: `EC2 Deploy`
   - Expiration: No expiration
   - Scope: ✅ `repo`
   - Copy the token (starts with `ghp_`)

2. **Clone on EC2:**
```bash
cd /home/ubuntu
git clone https://ghp_YOUR_TOKEN@github.com/RamThakkar/TradingCompanion.git
cd TradingCompanion

# Save token for future pulls
git remote set-url origin https://ghp_YOUR_TOKEN@github.com/RamThakkar/TradingCompanion.git
```

---

## Application Deployment

### Configure Environment Variables

```bash
cp docker/.env.example docker/.env
nano docker/.env
```

Fill in:
```env
SA_PASSWORD=YourStrongPassword@2024
ANGELONE_CLIENT_CODE=your_client_code
ANGELONE_CLIENT_PIN=your_pin
ANGELONE_TOTP_SECRET=your_totp_base32_secret
ANGELONE_API_KEY=your_api_key
```

Save: `Ctrl+O` → `Enter` → `Ctrl+X`

### Start Application

```bash
cd /home/ubuntu/TradingCompanion/docker
docker compose up -d --build
```

First run takes **3-5 minutes** (downloads SQL Server ~1.5GB, builds .NET app).

### Verify Containers Running

```bash
docker ps
```

Expected output (3 containers, all "Up"):
```
CONTAINER ID   IMAGE                                    STATUS          PORTS
xxxx           docker-api                               Up 30 seconds   0.0.0.0:5000->8080/tcp
xxxx           mcr.microsoft.com/mssql/server:2022-l..  Up (healthy)    0.0.0.0:1433->1433/tcp
xxxx           redis:7-alpine                           Up (healthy)    0.0.0.0:6379->6379/tcp
```

### Verify API Health

```bash
curl http://localhost:5000/health
# Should return: Healthy
```

---

## Domain & SSL Configuration

### Configure Nginx

```bash
# Create Nginx config
sudo tee /etc/nginx/sites-available/tradingcompanion > /dev/null << 'EOF'
server {
    listen 80;
    server_name sanra.click;

    location / {
        proxy_pass http://localhost:5000;
        proxy_http_version 1.1;
        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection "upgrade";
        proxy_set_header Host $host;
        proxy_set_header X-Real-IP $remote_addr;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_cache_bypass $http_upgrade;
        proxy_read_timeout 86400;
    }
}
EOF

# Enable site
sudo ln -sf /etc/nginx/sites-available/tradingcompanion /etc/nginx/sites-enabled/
sudo rm -f /etc/nginx/sites-enabled/default

# Test & restart
sudo nginx -t
sudo systemctl restart nginx
```

**Replace `sanra.click` with your actual domain if different.**

### Get SSL Certificate (Let's Encrypt)

```bash
sudo certbot --nginx -d sanra.click
```

- Enter email when prompted
- Agree to terms: `Y`
- Newsletter: `N`
- Redirect HTTP to HTTPS: Option `2`

Certificate auto-renews every 90 days.

### Install Certificate (if auto-install failed)

```bash
sudo certbot install --cert-name sanra.click
sudo systemctl restart nginx
```

---

## Accessing Services

| Service | URL | Purpose |
|---------|-----|---------|
| Dashboard | https://sanra.click/index.html | Live trading signals |
| Analysis | https://sanra.click/analysis.html | Daily/Weekly/Monthly analysis |
| Swagger API | https://sanra.click/swagger | API documentation & testing |
| Hangfire | https://sanra.click/hangfire | Background jobs monitor |
| Health Check | https://sanra.click/health | App health status |

### Test Dummy Signal

```bash
curl -X POST https://sanra.click/api/signal/generate-dummy \
  -H "Content-Type: application/json" \
  -d '{"symbol": "NIFTY"}'
```

Signal should appear on the dashboard immediately.

---

## Database Access

### From Your Laptop (SSMS / Azure Data Studio)

| Setting | Value |
|---------|-------|
| Server | `YOUR_ELASTIC_IP,1433` |
| Authentication | SQL Server Authentication |
| Login | `sa` |
| Password | Your SA_PASSWORD from .env |
| Trust server certificate | Yes |

**Prerequisite:** Port 1433 must be open in Security Group (restricted to your IP).

### From EC2 (command line)

```bash
docker exec -it tc-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P "YOUR_SA_PASSWORD" -C \
  -Q "SELECT name FROM sys.databases"
```

### Useful Queries

```sql
-- Today's signals
SELECT * FROM Signals WHERE GeneratedAt >= CAST(GETDATE() AS DATE) ORDER BY GeneratedAt DESC;

-- Trade journal with P&L
SELECT * FROM TradeJournals WHERE Status != 0 ORDER BY ExitTime DESC;

-- Setup win rates
SELECT SetupType, WinRate, TotalSignals FROM SetupAccuracies WHERE WindowMonths = 6;

-- Candle count per timeframe
SELECT TimeFrame, COUNT(*) as Total FROM Candles GROUP BY TimeFrame;

-- Daily data (indicators)
SELECT TOP 5 * FROM DailyData ORDER BY Date DESC;
```

---

## GitHub Actions (Auto-Deploy)

### Add Secrets to GitHub

1. GitHub → Repo → Settings → Secrets and variables → Actions
2. Add these secrets:

| Secret Name | Value |
|-------------|-------|
| `EC2_HOST` | Your Elastic IP |
| `EC2_SSH_KEY` | Full contents of `.pem` file |
| `SA_PASSWORD` | SQL Server password |
| `ANGELONE_CLIENT_CODE` | Angel One client code |
| `ANGELONE_CLIENT_PIN` | Angel One PIN |
| `ANGELONE_TOTP_SECRET` | TOTP base32 secret |
| `ANGELONE_API_KEY` | Angel One API key |

### How Auto-Deploy Works

```
Push to main → GitHub Actions triggers →
  1. SSH into EC2
  2. cd /home/ubuntu/TradingCompanion
  3. git pull origin main
  4. cd docker && docker compose down
  5. docker compose up -d --build
  6. Health check
  → Live in ~90 seconds
```

### Manual Deploy (if GitHub Actions not set up)

```bash
ssh -i tc-key.pem ubuntu@YOUR_ELASTIC_IP
cd /home/ubuntu/TradingCompanion
git pull origin main
cd docker
docker compose down && docker compose up -d --build
```

---

## Maintenance & Operations

### View Logs

```bash
# All services
docker compose logs -f

# Just API (last 100 lines)
docker compose logs --tail 100 -f api

# SQL Server
docker compose logs -f sqlserver
```

### Restart Services

```bash
cd /home/ubuntu/TradingCompanion/docker

# Restart just API (keep DB running)
docker compose restart api

# Restart everything
docker compose down && docker compose up -d

# Full rebuild (after code changes)
docker compose down && docker compose build --no-cache && docker compose up -d
```

### Database Backup

```bash
# Create backup
docker exec tc-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P "YOUR_PASSWORD" -C \
  -Q "BACKUP DATABASE TradingCompanion TO DISK='/var/opt/mssql/backup/tc_$(date +%Y%m%d).bak'"

# Copy backup to host
docker cp tc-sqlserver:/var/opt/mssql/backup/ ./backups/
```

### Update Application

```bash
cd /home/ubuntu/TradingCompanion
git pull origin main
cd docker
docker compose up -d --build
```

### Disk Cleanup

```bash
# Check disk usage
df -h

# Clean unused Docker images/containers
docker system prune -f

# Clean old Docker build cache
docker builder prune -f
```

### SSL Certificate Renewal

Certbot auto-renews, but to manually renew:
```bash
sudo certbot renew
sudo systemctl restart nginx
```

### Check Certificate Expiry

```bash
sudo certbot certificates
```

---

## Troubleshooting

| Issue | Diagnosis | Fix |
|-------|-----------|-----|
| Site not loading | `docker ps` — check containers | `docker compose up -d` |
| 502 Bad Gateway | API container crashed | `docker compose logs api` → fix error → rebuild |
| Database connection error | SQL Server not ready | Wait 30s, it's starting up. Check: `docker compose logs sqlserver` |
| Hangfire errors on startup | Normal — SQL Server takes 15-20s | Errors resolve after startup. Self-healing. |
| WebSocket not connecting | Nginx config missing upgrade headers | Verify Nginx config has `proxy_set_header Upgrade` |
| SSL cert expired | Auto-renew failed | `sudo certbot renew && sudo systemctl restart nginx` |
| Disk full | Docker images piling up | `docker system prune -af` |
| Out of memory | SQL Server using too much RAM | Upgrade to t3.large or add swap |
| No market data | Angel One auth failed | Check `.env` credentials, check logs for auth errors |
| DNS not resolving | Route 53 nameserver mismatch | Verify hosted zone NS matches domain registration NS |

### Quick Health Checks

```bash
# Is everything running?
docker ps

# API health
curl http://localhost:5000/health

# Can API reach SQL Server?
docker compose logs api | grep -i "migration"

# Can API reach Redis?
docker compose logs api | grep -i "redis"

# WebSocket working?
docker compose logs api | grep -i "WebSocket"
```

---

## Cost Breakdown

| Resource | Monthly Cost (USD) |
|----------|---|
| EC2 t3.medium (Mumbai, on-demand) | ~$30 |
| EBS 30GB gp3 | ~$2.40 |
| Elastic IP (attached) | $0 |
| Route 53 hosted zone | $0.50 |
| Data transfer (~5GB) | ~$1 |
| **Total** | **~$34/month** |

### Cost Optimization

- **Reserved Instance (1 year):** ~$20/month (save 33%)
- **Spot Instance:** ~$10/month (but can be interrupted)
- **Scheduled stop/start:** Stop EC2 outside market hours (save ~50%)

```bash
# Auto-stop at 4 PM IST, auto-start at 8:30 AM IST (via AWS EventBridge)
# Or manually:
# Stop: AWS Console → EC2 → Instance → Stop
# Start: AWS Console → EC2 → Instance → Start
```

---

## Security Notes (For Future Commercial Deployment)

| Item | Current State | Commercial Fix |
|------|--------------|----------------|
| API Authentication | Open (no API key enforced) | Enable ApiKeyAuthMiddleware |
| Hangfire Dashboard | Open to all | Add BasicAuth or IP whitelist |
| Swagger | Open | Gate behind IsDevelopment() |
| CORS | Allow all origins | Lock to specific domain |
| SQL Server port | Open to your IP | Remove from Security Group |
| SSH access | Key-based | Add fail2ban, change SSH port |

---

## File Locations on EC2

| Path | Contents |
|------|----------|
| `/home/ubuntu/TradingCompanion/` | Application source code |
| `/home/ubuntu/TradingCompanion/docker/.env` | Credentials (gitignored) |
| `/home/ubuntu/TradingCompanion/docker/` | Docker Compose files |
| `/etc/nginx/sites-available/tradingcompanion` | Nginx config |
| `/etc/letsencrypt/live/sanra.click/` | SSL certificates |
| `/var/log/nginx/` | Nginx access/error logs |
| Docker volume: `sqlserver_data` | SQL Server data files |
| Docker volume: `redis_data` | Redis persistence |
| Docker volume: `app_logs` | Application log files |

---

## Quick Reference Card

```bash
# SSH in
ssh -i tc-key.pem ubuntu@13.205.40.239

# Deploy latest code
cd ~/TradingCompanion && git pull && cd docker && docker compose up -d --build

# View live logs
cd ~/TradingCompanion/docker && docker compose logs -f api

# Restart
cd ~/TradingCompanion/docker && docker compose restart

# Stop
cd ~/TradingCompanion/docker && docker compose down

# Full rebuild (no cache)
cd ~/TradingCompanion/docker && docker compose down && docker compose build --no-cache && docker compose up -d

# Check status
docker ps && curl http://localhost:5000/health
```

---

*Last updated: July 12, 2026*
*Deployed at: https://sanra.click*
