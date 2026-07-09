# 📊 TradingCompanion

## Professional Trading Signal Generation & Execution Platform

### Overview

TradingCompanion is an enterprise-grade trading signal platform built with Clean Architecture. It evaluates 27 proprietary price-action setups across multiple timeframes (1-min, 5-min, 15-min, Daily) and generates high-probability trading signals for Nifty 50, Bank Nifty, and Sensex.

### Architecture

-   **Clean Architecture** (Domain, Application, Infrastructure, Core, API, Shared)
-   **Modular Monolithic** with future Microservices readiness
-   **Model-First** approach with Entity Framework
-   **Redis** for distributed caching
-   **Hangfire** for background jobs
-   **SignalR** for real-time updates
-   **Angel One SmartAPI** for market data

### Tech Stack

| Layer               | Technology                   |
| :------------------ | :--------------------------- |
| **Runtime**         | .NET 10                      |
| **Framework**       | ASP.NET Core 10              |
| **ORM**             | Entity Framework Core 10     |
| **Database**        | SQL Server 2022              |
| **Cache**           | Redis 7.0                    |
| **Background Jobs** | Hangfire 1.8                 |
| **Real-Time**       | SignalR 8.0                  |
| **External API**    | Angel One SmartAPI           |
| **Logging**         | Serilog                      |
| **Testing**         | xUnit, Moq, FluentAssertions |
| **CI/CD**           | GitHub Actions               |

### Project Structure
