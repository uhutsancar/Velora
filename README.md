<div align="center">

<img src=".github/assets/hero.svg" width="100%" alt="Velora: e-commerce, stitched together by events. A storefront, a back office and six .NET services on RabbitMQ, SQL Server and Redis" />

<br/>
<br/>

**A leather goods store with a customer storefront, a back office<br/>and an event-driven checkout that does not oversell.**

<br/>

![.NET](https://img.shields.io/badge/.NET-10-12100E?style=flat-square&logo=dotnet&logoColor=white)
![React](https://img.shields.io/badge/React-18-12100E?style=flat-square&logo=react&logoColor=61DAFB)
![TypeScript](https://img.shields.io/badge/TypeScript-5-12100E?style=flat-square&logo=typescript&logoColor=3178C6)
![RabbitMQ](https://img.shields.io/badge/RabbitMQ-3-12100E?style=flat-square&logo=rabbitmq&logoColor=FF6600)
![SQL Server](https://img.shields.io/badge/SQL_Server-2022-12100E?style=flat-square)
![Redis](https://img.shields.io/badge/Redis-7-12100E?style=flat-square&logo=redis&logoColor=FF4438)
<br/>
![Docker](https://img.shields.io/badge/Docker-Compose-12100E?style=flat-square&logo=docker&logoColor=2496ED)
![Kubernetes](https://img.shields.io/badge/Kubernetes-Helm-12100E?style=flat-square&logo=kubernetes&logoColor=326CE5)
![OpenTelemetry](https://img.shields.io/badge/OpenTelemetry-OTLP-12100E?style=flat-square&logo=opentelemetry&logoColor=F5A800)

<br/>

[Storefront](#the-storefront) ·
[Back office](#the-back-office) ·
[Architecture](#architecture) ·
[Checkout](#how-a-checkout-works) ·
[Reliability](#reliability) ·
[Getting started](#getting-started) ·
[Testing](#testing) ·
[Limitations](#known-limitations)

</div>

---

Velora is a full shop: customers browse, filter, save favourites, apply coupons and order; staff manage the catalogue, promotions and orders from a separate admin app. Behind both sit an API gateway and six .NET services, each with its own job and, where it needs one, its own database.

The interesting part is what happens after someone presses **Complete order**. The basket is priced again on the server, stock is held before payment, and every later step travels as an event that can be retried, rejected or undone.

> [!IMPORTANT]
> Payments run in sandbox mode only. There is no real payment provider yet, so in production mode the Payment service declines every charge. See [known limitations](#known-limitations).

## The storefront

<p align="center"><img src=".github/assets/storefront-home.webp" width="100%" alt="Storefront home page with the autumn leather collection campaign" /></p>

<table>
<tr>
<td width="50%"><img src=".github/assets/storefront-listing.webp" alt="Product listing with price, brand and colour filters and a result count for each" /></td>
<td width="50%"><img src=".github/assets/storefront-product.webp" alt="Product page for a brown leather briefcase with colour options, quantity and add to cart" /></td>
</tr>
<tr>
<td align="center"><sub>Filters with live counts for brand, colour and price</sub></td>
<td align="center"><sub>Product page with variants, stock and reviews</sub></td>
</tr>
<tr>
<td><img src=".github/assets/storefront-cart.webp" alt="Cart with two products and the VELORA10 coupon applied" /></td>
<td><img src=".github/assets/storefront-orders.webp" alt="Customer order history with paid and shipped orders" /></td>
</tr>
<tr>
<td align="center"><sub>Cart with a coupon, priced by the server</sub></td>
<td align="center"><sub>Order history and status in the customer account</sub></td>
</tr>
</table>

<table>
<tr>
<td width="33%"><img src=".github/assets/mobile-home.webp" alt="Home page on a phone" /></td>
<td width="33%"><img src=".github/assets/mobile-product.webp" alt="Product page on a phone" /></td>
<td width="33%"><img src=".github/assets/mobile-cart.webp" alt="Cart on a phone" /></td>
</tr>
</table>

- Search, categories, campaigns, wishlist, reviews, address book and order tracking
- Turkish and English interface. Catalogue content is in Turkish
- Each route is its own chunk, with metadata and structured data for search engines
- Cookie consent by category, help centre and legal pages

## The back office

<p align="center"><img src=".github/assets/admin-dashboard.webp" width="100%" alt="Admin dashboard with revenue, order count, average basket, a 30-day sales trend and order statuses" /></p>

<table>
<tr>
<td width="50%"><img src=".github/assets/admin-product-editor.webp" alt="Product editor with details, pricing, margin, classification and stock" /></td>
<td width="50%"><img src=".github/assets/admin-campaigns.webp" alt="Campaign management with six published campaigns" /></td>
</tr>
<tr>
<td align="center"><sub>Product editor: pricing and margin, images, variants, SEO</sub></td>
<td align="center"><sub>Campaigns that feed the storefront home page</sub></td>
</tr>
</table>

- Products, categories, brands, reviews, coupons, campaigns, orders and customers
- Sales trend, best sellers, stock value and low-stock warnings
- Three roles built from twelve permissions such as `products.write` and `orders.read`. The menu hides what you cannot use, and the API checks every request again

<sub>Screenshots are from a local stack. Products come from the built-in seed; customers, orders and order dates are sample data.</sub>

---

## Architecture

<p align="center"><img src=".github/assets/architecture.svg" width="100%" alt="Storefront and admin call the API gateway, which routes to Identity, Catalog, Basket and Order over HTTP. Basket, Catalog, Order, Payment and Notification exchange events through RabbitMQ" /></p>

| Service | Responsibility | Data |
|---|---|---|
| [Identity](SellingBuddy/src/Services/IdentityService) | Accounts, roles, permissions, sessions, addresses | SQL Server |
| [Catalog](SellingBuddy/src/Services/CatalogService) | Products, search, media, promotions, reviews, stock reservations | SQL Server + media volume |
| [Basket](SellingBuddy/src/Services/BasketService) | Cart, wishlist, coupon use, accepting a checkout | Redis |
| [Order](SellingBuddy/src/Services/OrderService) | Order status, saga coordination, sales analytics | SQL Server |
| [Payment](SellingBuddy/src/Services/PaymentService) | Sandbox payment step | – |
| [Notification](SellingBuddy/src/Services/NotificationService) | Order, payment and low-stock messages, written to the log for now | – |
| [API Gateway](SellingBuddy/src/ApiGateways/WebApiGateway) | Routing, token pre-check, rate limits, timeouts | – |

Services never read each other's database. They share only small building blocks for [security, errors and telemetry](SellingBuddy/src/BuildingBlocks/Common) and the [event bus](SellingBuddy/src/BuildingBlocks/EventBus), which can also run on Azure Service Bus.

---

## How a checkout works

<p align="center"><img src=".github/assets/checkout-journey.svg" width="100%" alt="A checkout in six steps: quote, accept, reserve, pay, settle and notify, with the order status under each step and what happens when one fails" /></p>

The customer gets an answer as soon as the order is accepted. Stock, payment and the final status follow within a second or two.

<details>
<summary><b>Full sequence diagram</b></summary>
<br/>

```mermaid
sequenceDiagram
    autonumber
    actor C as Customer
    participant B as Basket
    participant K as Catalog
    participant O as Order
    participant P as Payment
    participant N as Notification

    C->>B: POST /basket/checkout with x-request-id
    B->>K: Price this cart and coupon
    K-->>B: Authoritative quote
    B->>B: Save the checkout and its event in Redis
    B-->>C: 202 Accepted
    B--)O: OrderCreated
    O->>O: Save the order
    O--)K: OrderAwaitingValidation
    K->>K: Hold stock and coupon in one transaction
    alt Stock is available
        K--)O: StockReservationConfirmed
        O--)P: OrderStarted
        alt Payment approved
            P--)O: OrderPaymentSuccess
            O--)K: OrderPaid, reservation consumed
            O--)N: OrderPaid and OrderStatusChanged
        else Payment declined
            P--)O: OrderPaymentFailed, order cancelled
            P--)K: OrderPaymentFailed, stock released
        end
    else Out of stock
        K--)O: StockReservationRejected, order cancelled
    end
```

</details>

### Events

| Event | Published by | Consumed by |
|---|---|---|
| `OrderCreated` | Basket | Basket, Order |
| `OrderAwaitingValidation` | Order | Catalog |
| `StockReservationConfirmed` | Catalog | Order |
| `StockReservationRejected` | Catalog | Order |
| `OrderStarted` | Order | Payment |
| `OrderPaymentSuccess` | Payment | Order, Notification |
| `OrderPaymentFailed` | Payment | Order, Catalog, Notification |
| `OrderPaid` | Order | Catalog, Notification |
| `OrderStatusChanged` | Order | Notification |
| `ProductStockChanged` | Catalog | Notification |
| `ProductPriceChanged` | Catalog | Notification |
| `StockSettlementFailed` | Catalog | Notification |

### Order status

<p align="center"><img src=".github/assets/order-states.svg" width="100%" alt="Order status goes from awaitingvalidation to stockconfirmed, paid and shipped. Cancellation is possible only before payment" /></p>

---

## Reliability

### Two people cannot buy the last item

<p align="center"><img src=".github/assets/stock-race.svg" width="100%" alt="Recorded test: five buyers check out the last four items at once. Four orders are paid, the fifth is cancelled without a charge, and stock ends at zero" /></p>

Catalog holds every line of an order in one serializable SQL transaction, so either the whole order gets its stock or none of it does. A hold that is never paid for expires after 15 minutes, and the stock and coupon become available again. Payment knows that deadline and declines to charge after it. If a payment still arrives for stock that is gone, Catalog logs an error and publishes `StockSettlementFailed` so someone can refund it.

### An event is not lost between the database and the broker

<p align="center"><img src=".github/assets/outbox.svg" width="100%" alt="Transactional outbox: the change and the event are saved in one SQL transaction, a worker publishes the event with broker confirms, and failed messages go to a dead-letter queue" /></p>

Basket has no SQL database, so its outbox lives in Redis: accepting a checkout and queuing its event is one atomic script.

### A failing message is retried, then kept

A message whose handler throws waits 5 seconds in `<queue>.retry` and comes back, up to three times. After that it moves to `<queue>.dlx` and an error is logged. `EventBus__MaxRetryAttempts` and `EventBus__RetryDelaySeconds` change the numbers. Once the cause is fixed, put the messages back:

```powershell
$env:EventBus__UserName = '...'; $env:EventBus__Password = '...'
dotnet run --project tools/Velora.DlqReplay -- OrderService.OrderPaymentSuccess
```

<details>
<summary><b>Repeated requests and repeated events</b></summary>
<br/>

- Every checkout carries a UUID in `x-request-id`. Sending the same request again returns the same answer and creates nothing new. Reusing the id for a different request returns `409`.
- That UUID becomes the order id, so a redelivered `OrderCreated` finds the existing order and the existing reservation.
- Prices, discounts and stock numbers sent by the browser are ignored. Basket asks Catalog again right before accepting.
- Cart writes use a version check in Redis, so two open tabs cannot silently overwrite each other.
- Orders carry a SQL `rowversion`. When a payment and a cancellation hit the same order at once, the second write fails: the event is retried against the new status, and the back office gets a `409`.
- `ProductStockChanged` carries `AggregateVersion`, so a consumer that stores the stock can ignore an older event that arrives late.

</details>

<details>
<summary><b>Security</b></summary>
<br/>

- **Passwords** use PBKDF2-HMAC-SHA256 with 100,000 iterations and a salt per user. Five wrong attempts lock the account for 15 minutes.
- **Sessions** use a 60-minute access token and a 14-day refresh token that changes on every use and is stored only as a hash. Reusing an old one signs the user out everywhere.
- **Ownership** comes from the token, never from an id in the request body.
- **Card data** never enters the system. Only an opaque provider token is accepted.
- **Rate limits** per client and minute: 10 sign-ins, 5 registrations, 10 checkouts, 30 media requests, 300 for everything else.
- **Uploads** are checked for type and size and saved under generated names.
- **Containers** run as a non-root user. In Kubernetes they also have a read-only file system and no extra capabilities.
- **CI** scans for leaked secrets and vulnerable dependencies, generates an SBOM and signs the images.

</details>

<details>
<summary><b>Errors, health and tracing</b></summary>
<br/>

- Every service returns RFC 9457 problem details with an error code and a trace id. Details stay hidden in production.
- Liveness and readiness are separate, so a database outage takes a service out of traffic without restarting it.
- OpenTelemetry traces follow a request through HTTP, SQL and RabbitMQ. Point the OTLP exporter at your own collector; none is included.

</details>

---

## Getting started

You need **Docker Desktop** and **PowerShell**. SQL Server, RabbitMQ, Redis and nine application containers run together, so 6 GB of memory or more for Docker is recommended.

### 1. Clone and create `.env`

The repository contains no secrets and no template for them. This creates a local file with fresh random values:

```powershell
git clone https://github.com/uhutsancar/Velora.git
cd Velora
```

```powershell
if (Test-Path .env) { throw '.env already exists' }
function New-Secret { [guid]::NewGuid().ToString('N') }
$sql = "Aa1!$(New-Secret)"; $rabbit = New-Secret; $admin = "Aa1!$(New-Secret)"
@"
AUTH_SIGNING_KEY=$(New-Secret)$(New-Secret)
SQL_SA_PASSWORD=$sql
VELORA_SQL_PASSWORD=$sql
REDIS_PASSWORD=$(New-Secret)
RABBITMQ_USER=velora
RABBITMQ_PASSWORD=$rabbit
EventBus__UserName=velora
EventBus__Password=$rabbit
VELORA_RABBITMQ_USER=velora
VELORA_RABBITMQ_PASSWORD=$rabbit
SEED_ADMIN_EMAIL=admin@velora.com
SEED_ADMIN_PASSWORD=$admin
VELORA_SEED_ADMIN_PASSWORD=$admin
VELORA_ADMIN_EMAIL=admin@velora.com
VELORA_ADMIN_PASSWORD=$admin
API_PUBLIC_URL=http://localhost:5000
MEDIA_PUBLIC_URL=http://localhost:5000
STOREFRONT_ORIGIN=http://localhost:8080
ADMIN_ORIGIN=http://localhost:8081
PAYMENT_MODE=Sandbox
PAYMENT_ALLOW_SANDBOX=true
"@ | Set-Content .env -Encoding ascii
```

### 2. Build and start

```powershell
docker compose -f docker-compose.prod.yml up -d --build
docker compose -f docker-compose.prod.yml ps
```

The first build takes several minutes. If RabbitMQ is slow on its first start and Compose reports it as unhealthy, run `up -d` again.

| What | Address | Sign in with |
|---|---|---|
| Storefront | http://localhost:8080 | Register a new account |
| Admin | http://localhost:8081 | `SEED_ADMIN_EMAIL` and `SEED_ADMIN_PASSWORD` from `.env` |
| API gateway | http://localhost:5000 | – |
| RabbitMQ | http://localhost:15673 | `RABBITMQ_USER` and `RABBITMQ_PASSWORD` from `.env` |

### 3. Place an order

The database starts with 47 products, 8 brands, 6 campaigns and 5 coupons. Add something to the cart, try the coupon `VELORA10` and go to checkout. The payment field is filled with `sandbox_approved_demo`. Change it to anything else to see a declined payment cancel the order and release the stock.

`docker compose -f docker-compose.prod.yml down` stops everything and keeps the data. Add `-v` to delete it.

<details>
<summary><b>Develop with hot reload</b></summary>
<br/>

Only the infrastructure runs in Docker here. You also need the [.NET SDK 10.0.301](global.json), Node.js 20.11 or newer and pnpm 9.

```powershell
.\scripts\run-backend.ps1     # starts the infrastructure, then each service in its own window
```

In a second terminal:

```powershell
cd velora
pnpm install --frozen-lockfile
pnpm dev
```

| What | Address |
|---|---|
| Storefront | http://localhost:5173 |
| Admin | http://localhost:5174 |
| API gateway | http://localhost:5000 |
| Swagger | http://localhost:5005/swagger (Identity), `:5004` (Catalog), `:5003` (Basket), `:5002` (Order) |
| Consul | http://localhost:8500 |
| RabbitMQ | http://localhost:15672 |
| SQL Server | `localhost,1444` |

The gateway starts last because it finds the other services through Consul. Compose and Kubernetes use their own DNS instead. To start services one by one, follow the [command list](docs/CALISTIRMA-KOMUTLARI.md).

</details>

<details>
<summary><b>Run on Kubernetes</b></summary>
<br/>

Turn on Kubernetes in Docker Desktop and install Helm, then:

```powershell
. .\scripts\load-env.ps1
.\scripts\build-local-images.ps1
.\scripts\velora-k8s.ps1 up
.\scripts\velora-k8s.ps1 open
```

Storefront is on port `30080`, admin on `30081` and the gateway on `30000`. One Helm chart covers all nine workloads, with values for local, dev, staging and production. Migrations run as separate Jobs before a rollout. Details are in the [Kubernetes guide](deploy/README.md).

</details>

<details>
<summary><b>If something does not work</b></summary>
<br/>

| Problem | Fix |
|---|---|
| `VELORA_SQL_PASSWORD tanimli degil` | Load `.env` into that terminal: `. .\scripts\load-env.ps1`. The dot at the start matters |
| RabbitMQ rejects the password | It reads the credentials only when its volume is first created. Restore the old values, or delete the volume with `down -v`, which also deletes the other local data |
| The gateway answers `502` | A service behind it is still starting. With hot reload, check its health at http://localhost:8500 |
| An order stays at `stockconfirmed` | Payment is not running or cannot reach RabbitMQ. After 15 minutes the hold expires and the order is cancelled |
| Every payment is declined | `PAYMENT_MODE=Sandbox` and `PAYMENT_ALLOW_SANDBOX=true` must both be set |
| Product images return `404` | `MEDIA_PUBLIC_URL` must not end with `/media` |
| Services crash or restart at random | Usually too little memory. Run Compose or Kubernetes, not both |

</details>

---

## Testing

```powershell
cd velora
pnpm lint
pnpm typecheck
pnpm test          # 127 unit tests
pnpm test:e2e      # browser tests, needs the running backend
```

```powershell
dotnet test SellingBuddy.sln -c Release
```

Most confidence comes from scripts that use a running system the way a customer and an administrator would:

| Script | What it checks | Checks |
|---|---|---:|
| [`verify-stack.py`](scripts/verify-stack.py) | Every API area, a full purchase, permissions, admin changes reaching the storefront | 61 |
| [`verify-eventbus.py`](scripts/verify-eventbus.py) | Each event reaches each queue and has its effect, nothing lands in a dead-letter queue | 36 |
| [`verify-live-load.py`](scripts/verify-live-load.py) | Simultaneous buyers, stock never below zero, latency | 23 |
| [`verify-chart.py`](scripts/verify-chart.py) | Helm chart rules for every environment. Needs no running stack | 54 |

```powershell
. .\scripts\load-env.ps1
$env:VELORA_RABBITMQ = 'http://127.0.0.1:15673'   # Compose port; leave it out with hot reload
python scripts/verify-stack.py
```

They create test customers and orders, so use a stack whose data you do not need. The [last recorded run](docs/CANLI-TEST-SONUCLARI-2026-11-24.md), on 24 November 2026, passed on both Compose and Kubernetes. It also restarted RabbitMQ, and all 15 consumers reconnected on their own.

---

## Tech stack

| Layer | Technology |
|---|---|
| **Backend** | .NET 10, ASP.NET Core, EF Core 10, MediatR, Polly |
| **Gateway** | Ocelot, with Consul for local development |
| **Messaging** | RabbitMQ. Azure Service Bus as an option |
| **Data** | SQL Server 2022, Redis 7 |
| **Storefront** | React 18, TypeScript, Vite 6, Redux Toolkit Query, Tailwind CSS, Framer Motion, i18next |
| **Admin** | React 18, TypeScript, Vite 6, Redux Toolkit Query, MUI, MUI Data Grid, ECharts |
| **Shared frontend code** | pnpm workspace with the API client, Zod schemas, translations and design tokens |
| **Tests** | MSTest, Vitest, Testing Library, Playwright |
| **Operations** | Docker Compose, Helm, OpenTelemetry, GitHub Actions |

## Repository layout

```text
SellingBuddy/
  src/ApiGateways/         Ocelot gateway
  src/BuildingBlocks/      security, errors, telemetry and the event bus
  src/Services/            Identity, Catalog, Basket, Order, Payment, Notification
  tests/                   backend tests
velora/
  apps/storefront/         customer app
  apps/admin/              back office
  packages/shared/         API client, schemas, translations, design tokens
deploy/                    Helm chart and local Kubernetes infrastructure
scripts/                   start, build, deploy and verification scripts
docs/                      setup guides, test results and readiness status
tools/                     Azure Service Bus observer, dead-letter replay
```

The backend lives under `SellingBuddy`, the name the solution started with.

## Known limitations

- **No real payments.** A provider integration, signed webhooks, refunds and reconciliation are still to be built.
- **No e-mail or SMS.** Notification handles the events but only writes to the log.
- **Payment has no outbox.** It has no database and publishes its result directly. If RabbitMQ does not confirm in time, the message it was handling is retried, so a real provider must use the order id as its idempotency key.
- **Notification does not remember what it handled.** A repeated event is only a repeated log line today. Sending real e-mail needs a table of processed event ids first.
- **Catalog runs as one replica** because uploaded images are on a local volume. Object storage comes first.
- **Tokens are in `localStorage`,** which is exposed if the site ever has an XSS hole. Http-only cookies are planned.
- **Not built yet:** password reset, two-factor sign-in, a full audit log, and tested backup and restore.

The complete list, with status and evidence for each item, is in the [production readiness document](docs/URETIME-HAZIRLIK-DURUMU.md).

## Documentation

The guides are in Turkish.

| Document | Contents |
|---|---|
| [Local setup](docs/LOKAL-CALISTIRMA.md) | Step by step for hot reload, Compose and Kubernetes |
| [Command list](docs/CALISTIRMA-KOMUTLARI.md) | The same, as commands to copy |
| [Kubernetes guide](deploy/README.md) | Chart structure, environments and daily operations |
| [Live test results](docs/CANLI-TEST-SONUCLARI-2026-11-24.md) | What was tested, with numbers |
| [Production readiness](docs/URETIME-HAZIRLIK-DURUMU.md) | What is done, partial or open |

---

<div align="center">

<sub>Built by <a href="https://github.com/uhutsancar">Uhut Sancar</a>. Velora is a fictional brand.</sub>

</div>
