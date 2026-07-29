# Deployment — Quick Reference

Live at: **https://sanra.click**

---

## Architecture

```
Internet → Route 53 (sanra.click) → EC2 (t3.medium, Mumbai)
                                        ├── Nginx (reverse proxy + SSL)
                                        ├── Docker: tc-api (:8080)
                                        ├── Docker: tc-sqlserver (:1433)
                                        └── Docker: tc-redis (:6379)
```

---

## Deploy (After PR Merge)

```bash
ssh ubuntu@<EC2-IP>
cd ~/TradingCompanion
git pull origin main
cd docker
docker compose build --no-cache api
docker compose up -d
```

**If build uses cache (old code):**
```bash
docker compose build --no-cache api && docker compose up -d --force-recreate api
```

---

## Verify After Deploy

```bash
# Container running
docker ps

# API started
docker logs tc-api --tail 20

# WebSocket connected
docker logs tc-api | grep "Connected to Angel One"

# Futures subscribed
docker logs tc-api | grep "Subscribed"

# Candles flowing
docker logs tc-api --tail 10 | grep "candle stored"

# PDC loaded
docker logs tc-api | grep "PDC"
```

---

## Common Issues

| Symptom | Cause | Fix |
|---------|-------|-----|
| Change showing wrong value | PDC stale / REST auth expired | Check `grep "Market data"` logs |
| Volume = 0 | Futures not subscribed | Check `grep "Subscribed"` for NFO/BFO tokens |
| Day Type "Pending" | Container restarted after 9:45 AM | Wait for next 5-min candle after dead zone |
| Compression stuck at 100% | After 3:30 PM stale state | Normal — resets on next day or page refresh |
| Build uses cached layers | Docker layer cache | Use `--no-cache` flag |
| No signals firing | Dead zone / max signals reached | Check `grep "TRIGGER\|blocked"` logs |

---

## Database Access

```bash
docker exec tc-sqlserver /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P "YourPassword" -C \
  -Q "SELECT TOP 5 * FROM Candles ORDER BY Timestamp DESC"
```

---

## Useful Queries

Today's candles:
```sql
SELECT s.Code, c.TimeFrame, COUNT(*) as Total
FROM Candles c JOIN Symbols s ON c.SymbolId = s.Id
WHERE CAST(c.Timestamp AS DATE) = CAST(GETDATE() AS DATE)
GROUP BY s.Code, c.TimeFrame
```

Today's signals:
```sql
SELECT s.Code, sig.Setup, sig.SignalType, sig.EntryPrice, sig.StopLoss, sig.Target1, sig.GeneratedAt
FROM Signals sig JOIN Symbols s ON sig.SymbolId = s.Id
WHERE CAST(sig.GeneratedAt AS DATE) = CAST(GETDATE() AS DATE)
```

DailyData (PDC check):
```sql
SELECT TOP 3 s.Code, d.Date, d.PDC, d.ATR14, d.ADX14
FROM DailyDatas d JOIN Symbols s ON d.SymbolId = s.Id
ORDER BY d.Date DESC
```

---

## SSL Renewal

Let's Encrypt auto-renews via certbot. If expired:
```bash
sudo certbot renew
sudo nginx -s reload
```

---

## Logs

```bash
# All logs
docker logs tc-api

# Last 100 lines
docker logs tc-api --tail 100

# Follow live
docker logs tc-api -f

# Filter specific
docker logs tc-api | grep -i "error\|warn"
```
