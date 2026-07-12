# TradingCompanion — AWS Deployment Guide

## Architecture

```
Internet → Route 53 (your domain) → EC2 (t3.medium)
                                       ├── Nginx (reverse proxy + SSL)
                                       ├── Docker: TradingCompanion API (:5000)
                                       ├── Docker: SQL Server 2022 (:1433)
                                       └── Docker: Redis 7 (:6379)
```

**Estimated cost: ~$30/month** (t3.medium on-demand)

---

## Step-by-Step Setup (15 minutes)

### 1. Launch EC2 Instance (AWS Console)

1. Go to **EC2 → Launch Instance**
2. **Name:** TradingCompanion
3. **AMI:** Ubuntu Server 24.04 LTS
4. **Instance type:** `t3.medium` (2 vCPU, 4GB RAM)
5. **Key pair:** Create new → Download `.pem` file → Save it safely
6. **Storage:** 30 GB gp3
7. **Security Group:** Create new with these rules:

| Type | Port | Source | Purpose |
|------|------|--------|---------|
| SSH | 22 | My IP | Your access only |
| HTTP | 80 | 0.0.0.0/0 | Web traffic |
| HTTPS | 443 | 0.0.0.0/0 | SSL web traffic |

8. **Launch** the instance
9. Note the **Public IP** (e.g., `13.234.56.78`)

### 2. Point Domain to EC2

1. Go to **Route 53** → Your hosted zone
2. Create **A Record:**
   - Name: `trading.yourdomain.com` (or leave blank for root)
   - Type: A
   - Value: Your EC2 Public IP
   - TTL: 300

### 3. Run Setup Script on EC2

```bash
# SSH into your EC2
ssh -i your-key.pem ubuntu@YOUR_EC2_IP

# Download and run setup script
curl -fsSL https://raw.githubusercontent.com/RamThakkar/TradingCompanion/main/infrastructure/ec2-setup.sh | bash
```

### 4. Configure Credentials

```bash
# Edit the .env file with your Angel One credentials
nano /home/ubuntu/TradingCompanion/docker/.env
```

Fill in:
```
SA_PASSWORD=YourStrongPassword@2024
ANGELONE_CLIENT_CODE=your_code
ANGELONE_CLIENT_PIN=your_pin
ANGELONE_TOTP_SECRET=your_totp_secret
ANGELONE_API_KEY=your_api_key
```

### 5. Update Nginx with Your Domain

```bash
sudo sed -i 's/YOUR_DOMAIN.com/trading.yourdomain.com/g' /etc/nginx/sites-available/tradingcompanion
sudo nginx -t && sudo systemctl restart nginx
```

### 6. Start the Application

```bash
cd /home/ubuntu/TradingCompanion/docker
docker compose up -d

# Watch logs
docker compose logs -f api
```

### 7. Get SSL Certificate (HTTPS)

```bash
sudo certbot --nginx -d trading.yourdomain.com
# Follow prompts, enter email, agree to terms
# Auto-renews every 90 days
```

### 8. Verify Everything

```bash
# Health check
curl https://trading.yourdomain.com/health

# Dashboard
# Open in browser: https://trading.yourdomain.com/index.html
```

---

## GitHub Actions (Automatic Deployment)

After initial setup, every push to `main` auto-deploys.

### Add Secrets to GitHub Repository

Go to: **GitHub → Settings → Secrets → Actions** → Add these:

| Secret Name | Value |
|-------------|-------|
| `EC2_HOST` | Your EC2 Public IP (e.g., `13.234.56.78`) |
| `EC2_SSH_KEY` | Contents of your `.pem` file (full text) |
| `SA_PASSWORD` | Your SQL Server password |
| `ANGELONE_CLIENT_CODE` | Angel One client code |
| `ANGELONE_CLIENT_PIN` | Angel One PIN |
| `ANGELONE_TOTP_SECRET` | Angel One TOTP secret |
| `ANGELONE_API_KEY` | Angel One API key |

### How it works:

```
Push to main → GitHub Actions →
  1. SSH into EC2
  2. git pull origin main
  3. docker compose down
  4. docker compose up -d --build
  5. Health check → ✅ Live
```

---

## Monitoring & Maintenance

### View Logs
```bash
# All services
docker compose logs -f

# Just the API
docker compose logs -f api

# Last 100 lines
docker compose logs --tail 100 api
```

### Restart
```bash
cd /home/ubuntu/TradingCompanion/docker
docker compose restart api
```

### Update Manually (if GitHub Actions not set up)
```bash
cd /home/ubuntu/TradingCompanion
git pull origin main
cd docker
docker compose up -d --build
```

### Check Disk Space
```bash
df -h
docker system prune -f  # Clean unused images
```

### Database Backup
```bash
docker exec tc-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P "YOUR_PASSWORD" -C \
  -Q "BACKUP DATABASE TradingCompanion TO DISK='/var/opt/mssql/backup/tc_backup.bak'"
```

---

## Cost Breakdown

| Resource | Monthly Cost |
|----------|---|
| EC2 t3.medium (on-demand) | ~$30 |
| EBS 30GB gp3 | ~$2.40 |
| Route 53 hosted zone | $0.50 |
| Data transfer (light) | ~$1 |
| **Total** | **~$34/month** |

**With Reserved Instance (1 year):** ~$20/month

---

## Troubleshooting

| Issue | Fix |
|-------|-----|
| API not starting | `docker compose logs api` — check for migration errors |
| SQL Server OOM | EC2 too small — upgrade to t3.large (8GB) |
| Redis connection refused | `docker compose restart redis` |
| SSL cert expired | `sudo certbot renew` |
| Disk full | `docker system prune -af` |
| WebSocket not connecting | Check Nginx config has WebSocket headers |
