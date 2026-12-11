# Cinemagic

A Romanian online cinema store built for the E-Commerce course (2026–2027). Customers can browse screenings, buy movie tickets (with seat selection), home video editions, merchandise and snacks in a single cart, and pay through Stripe in test mode. Administrators manage products, categories, orders and reviews, and follow sales on a dashboard.

**Team:** Corina Mateescu (Orders & Payments) · Alexandra Tituleasa (Storefront / UI-UX) · Anda Mateescu (Accounts, Admin & Quality)

---

## Technology stack

| Layer | Technology |
|---|---|
| Backend | ASP.NET Core MVC (.NET 10, C#) |
| Frontend | Razor views + Bootstrap 5, Chart.js for the sales dashboard |
| Database | SQLite + Entity Framework Core (migrations and seed data applied automatically at startup) |
| Payments | Stripe Checkout in **test mode**, confirmed through the Stripe webhook |
| Other | BCrypt.Net-Next (password hashing), xUnit (automated tests), GitHub |

---

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Git
- Optional: Visual Studio 2026, and the [Stripe CLI](https://docs.stripe.com/stripe-cli) to test payments locally

---

## Installation and running

```bash
git clone <repository-url>
cd Cinemagic
dotnet run --project Cinemagic --launch-profile https
```

Open **https://localhost:7283**. On first start the application creates the SQLite database (`cinemagic.db`), applies the migrations and loads the seed data (products, categories, cinemas, screenings and test accounts). No other setup is needed to browse the store, use the admin panel or run the tests.

### Payments (Stripe test mode)

Secrets are not stored in the repository. To enable payments, set the test keys with .NET user secrets (run from the `Cinemagic` project folder):

```bash
dotnet user-secrets set "Stripe:SecretKey" "sk_test_..."
dotnet user-secrets set "Stripe:WebhookSecret" "whsec_..."
```

To receive the webhook locally, run in a second terminal:

```bash
stripe login
stripe listen --forward-to https://localhost:7283/stripe/webhook
```

`stripe listen` prints the `whsec_...` value used above. Only test keys are used; no real cards.

**Test cards**

| Card | Result |
|---|---|
| `4242 4242 4242 4242` | Payment succeeds |
| `4000 0000 0000 0002` | Payment is declined |

Use any future expiry date and any CVC.

---

## Test accounts

| Role | Email | Password |
|---|---|---|
| Administrator | `admin@cinemagic.local` | `Admin123!` |
| Customer | `customer@cinemagic.local` | `Customer123!` |

New customer accounts can be created from **Account → Register**.

---

## Automated tests

From the repository root:

```bash
dotnet test
```

The `Cinemagic.Tests` project (xUnit) contains **45 tests**. They use a temporary SQLite database, so the local `cinemagic.db` is not changed, and they do not need Stripe keys.

| Area | Tests |
|---|---|
| Cart rules (A3) | quantities above stock are rejected; a valid quantity is added; a second add over stock keeps the previous quantity |
| Total calculation | total = subtotal + delivery − discount; empty order costs only the delivery |
| Payment confirmation / order status (A6, A9) | allowed and forbidden status transitions; only the system (webhook) path can set Pending → Paid, the administrator cannot; conditional status update in the database |
| Security (A10) | every POST action validates the anti-forgery token; every admin controller requires the Admin role; a regular customer gets 403 on admin pages; anonymous users are sent to login |
| Reviews (B3) | only customers with a paid order can review; one review per customer and product; hidden reviews are excluded from the average |
| Sales dashboard (B4) | only paid orders are counted; every day of the interval is shown; top 5 products; interval validation |

---

## Mandatory requirements

| Code | Requirement | Owner | Status |
|---|---|---|---|
| A1 | Product catalog | Alexandra | ✅ |
| A2 | Basic search | Alexandra | ✅ |
| A3 | Shopping cart | Alexandra | ✅ |
| A4 | User accounts (BCrypt, roles, saved addresses) | Anda | ✅ |
| A5 | Checkout | Corina | ✅ |
| A6 | Sandbox payment (Stripe webhook) | Corina | ✅ |
| A7 | Stock management | Corina | ✅ |
| A8 | Order history | Corina | ✅ |
| A9 | Administration panel | Anda | ✅ |
| A10 | Basic security | Anda | ✅ |
| A11 | Responsive design | Alexandra | ✅ |
| A12 | Automated tests | Anda | ✅ |

### Administration panel (A9) and security (A10)

- Admin pages are under `/Admin` and are protected on the server with `[Authorize(Roles = "Admin")]`. A regular customer is sent to `/Account/AccessDenied`, which returns **HTTP 403**.
- **Products:** CRUD with paging, search and category filter. Image upload accepts JPG, PNG and WEBP up to 2 MB and checks the file signature, not only the extension. Products used in orders or screenings are deactivated instead of deleted, so order history stays intact; inactive products are hidden from the store.
- **Categories:** CRUD with unique names; only empty categories can be deleted.
- **Orders:** list filtered by status. Status changes follow the flow `Pending (Unpaid) → Paid → Shipped → Delivered`, or `Cancelled` from Pending or Paid. Pending → Paid is set only by the signed Stripe webhook, never by an administrator. The status update is conditional, so two simultaneous changes cannot overwrite each other.
- All POST actions use anti-forgery tokens, forms are validated on the server, and database access goes through Entity Framework Core (parameterised queries).

---

## Implemented bonuses

| Code | Bonus | Owner | Where to see it |
|---|---|---|---|
| B1 | Filtered search | Alexandra | Snacks / Merch: combinable filters by category, price and availability, sorting, filters kept in the URL |
| B2 | Recommendations | Alexandra | "Similar Films" on the film page, personalised recommendations on the home page |
| B3 | Reviews and ratings | Anda | Average rating on catalog cards; review section on the film page and on `/Reviews/Product/{id}`; only customers with a paid order can review; administrators hide reviews in **Admin → Reviews** |
| B4 | Sales dashboard | Anda | **Admin → Dashboard**: daily sales chart, top 5 products and average order value for a selected interval |
| B5 | Discount codes | Corina | Checkout |
| B6 | Transactional email | Corina | Order confirmation sent through Mailtrap |
| B7 | Wishlist | Alexandra | ♥ button on products, **Wishlist** page with Move to Cart |

---

## Project structure

```
Cinemagic/                 ASP.NET Core MVC application
  Controllers/             Store, account, cart, checkout and review controllers
  Controllers/Admin/       Admin panel (dashboard, products, categories, orders, reviews)
  Services/                Business logic (order status, reviews, sales dashboard, image upload, payments)
  Data/                    ApplicationDbContext, migrations and seed data
  Models/                  Entities and view models
  ViewComponents/          Review section
  Views/                   Razor views
  wwwroot/                 CSS, JavaScript, images, Chart.js
Cinemagic.Tests/           xUnit tests
```

---

## AI tools used

As allowed by the course rules, the team used AI assistants. All generated code was reviewed, tested and adapted by the team, and every member can explain the code they submitted.

| Tool | 
|---|---|
| **Claude** (Anthropic) | 
| **Gemini Pro** (Google) |
