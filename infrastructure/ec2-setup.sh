#!/bin/bash
# ============================================================
# TradingCompanion — EC2 One-Time Setup Script
# Run this ONCE on a fresh Ubuntu 24.04 EC2 instance
#
# Usage: ssh ubuntu@YOUR_EC2_IP "bash -s" < ec2-setup.sh
# Or:    ssh into EC2, then: bash ec2-setup.sh
# ============================================================

set -e
echo "=== TradingCompanion EC2 Setup Starting ==="

# 1. Update system
echo ">>> Updating system packages..."
sudo apt-get update -y && sudo apt-get upgrade -y

# 2. Install Docker
echo ">>> Installing Docker..."
curl -fsSL https://get.docker.com | sudo sh
sudo usermod -aG docker ubuntu
sudo systemctl enable docker
sudo systemctl start docker

# 3. Install Docker Compose (v2 — comes with Docker now)
echo ">>> Docker Compose version:"
docker compose version

# 4. Install Git
echo ">>> Installing Git..."
sudo apt-get install -y git curl jq

# 5. Clone the repository
echo ">>> Cloning TradingCompanion..."
cd /home/ubuntu
if [ -d "TradingCompanion" ]; then
    echo "Directory exists, pulling latest..."
    cd TradingCompanion && git pull origin main
else
    git clone https://github.com/RamThakkar/TradingCompanion.git
    cd TradingCompanion
fi

# 6. Create .env file (you'll fill this in)
echo ">>> Creating .env template..."
if [ ! -f docker/.env ]; then
    cp docker/.env.example docker/.env
    echo ""
    echo "=========================================="
    echo "IMPORTANT: Edit docker/.env with your credentials!"
    echo "  nano docker/.env"
    echo "=========================================="
fi

# 7. Set permissions
sudo chown -R ubuntu:ubuntu /home/ubuntu/TradingCompanion

# 8. Install Nginx (reverse proxy for HTTPS)
echo ">>> Installing Nginx..."
sudo apt-get install -y nginx

# 9. Install Certbot (Let's Encrypt SSL)
echo ">>> Installing Certbot for SSL..."
sudo apt-get install -y certbot python3-certbot-nginx

# 10. Create Nginx config (placeholder — update with your domain)
echo ">>> Creating Nginx config..."
sudo tee /etc/nginx/sites-available/tradingcompanion > /dev/null << 'NGINX'
server {
    listen 80;
    server_name YOUR_DOMAIN.com;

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

        # WebSocket support (SignalR)
        proxy_read_timeout 86400;
    }
}
NGINX

sudo ln -sf /etc/nginx/sites-available/tradingcompanion /etc/nginx/sites-enabled/
sudo rm -f /etc/nginx/sites-enabled/default
sudo nginx -t && sudo systemctl restart nginx

echo ""
echo "=== EC2 Setup Complete! ==="
echo ""
echo "Next steps:"
echo "1. Edit docker/.env:  nano /home/ubuntu/TradingCompanion/docker/.env"
echo "2. Update Nginx domain: sudo nano /etc/nginx/sites-available/tradingcompanion"
echo "3. Start the app:  cd /home/ubuntu/TradingCompanion/docker && docker compose up -d"
echo "4. Get SSL cert:   sudo certbot --nginx -d YOUR_DOMAIN.com"
echo "5. Verify:         curl http://localhost:5000/health"
echo ""
echo "GitHub Actions will auto-deploy on every push to main after you add secrets."
