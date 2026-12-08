using Cinemagic.Models;
using Cinemagic.Services;

namespace Cinemagic.Data
{
    public static class DbSeeder
    {
        private sealed record FilmSeed(string Title, string Description, int Minutes, DateTime Release,
            string Rating, string[] Genres, string[] Cast, decimal Price, string ImageURL);

        public static void Seed(ApplicationDbContext db)
        {
            if (db.Categories.Any()) return;

            var scheduleService = new ScreeningScheduleService();

            // Categories
            var catTickets = new Category { Name = "Movie Tickets", Description = "Tickets for screenings in our cinemas." };
            var catMerch = new Category { Name = "Merch", Description = "Posters, mugs, bags and collectibles." };
            var catSnacks = new Category { Name = "Snacks & Gift Cards", Description = "Popcorn, drinks and gift cards." };

            // Genres
            var genreNames = new[] { "Thriller", "Mystery", "Drama", "Adventure", "Sci-Fi", "Action", "Comedy", "Romance", "Family", "Horror", "Animation" };
            var genres = genreNames.Select(n => new Genre { Name = n }).ToDictionary(g => g.Name);

            // People (regizorii existenți + actorii reali, verificați pentru fiecare film)
            var people = new[]
                {
                    // Regizori (existenți)
                    "Ilinca Ardeleanu", "Matei Corbea", "Sofia Lazarescu", "Darius Vlaicu",
                    // Baiat de Milioane
                    "Mircea Bravo", "Adonis Tanța", "Adrian Cucu", "Cătălin Herlo", "Crina Dumitrașcu",
                    // Other Mommy
                    "Jessica Chastain", "Jay Duplass", "Arabella Olivia Clark", "Dichen Lachman", "Karen Allen",
                    // Clayface
                    "Tom Rhys Harries", "Naomi Ackie", "Max Minghella", "Eddie Marsan", "David Dencik",
                    // Nightborn
                    "Seidi Haarla", "Rupert Grint", "Pamela Tola", "Pirkko Saisio",
                    // Craciun Amar
                    "Bárbara Lennie", "Leonardo Sbaraglia", "Aitana Sánchez-Gijón", "Victoria Luengo", "Milena Smit", "Quim Gutiérrez",
                    // Primetime
                    "Bartosz Bielenia", "Magdalena Popławska", "Andrzej Kłak", "Monika Frajczyk",
                    // Ratiune si Simtire
                    "Daisy Edgar-Jones", "Esmé Creed-Miles", "George MacKay", "Caitríona Balfe", "Frank Dillane", "Fiona Shaw",
                    // Forgotten Island (voci)
                    "H.E.R.", "Liza Soberano", "Lea Salonga", "Dave Franco", "Jenny Slate", "Manny Jacinto",
                    // Delta Salbatica (naratoare)
                    "Medeea Marinescu"
                }
                .Distinct()
                .Select(n => new Person { FullName = n })
                .ToDictionary(p => p.FullName);

            // Movie Catalog
            var films = new[]
            {
                new FilmSeed("Baiat de Milioane", "A comedy full of twists and hearty humor.", 100, new DateTime(2026, 2, 13), "AP-12", new[] { "Comedy" }, new[] { "Mircea Bravo", "Adonis Tanța", "Adrian Cucu", "Cătălin Herlo", "Crina Dumitrașcu" }, 34.90m, "/images/Baiat_de_milioane.jpg"),
                new FilmSeed("Other Mommy", "A dark psychological thriller that tests the limits of your courage.", 93, new DateTime(2025, 11, 21), "N-15", new[] { "Horror", "Thriller" }, new[] { "Jessica Chastain", "Jay Duplass", "Arabella Olivia Clark", "Dichen Lachman", "Karen Allen" }, 32.90m, "/images/Cealalta_Mama.jpg"),
                new FilmSeed("Clayface", "Intense action and mystery in an unforgiving metropolis.", 105, new DateTime(2026, 3, 27), "N-15", new[] { "Action", "Horror", "Thriller" }, new[] { "Tom Rhys Harries", "Naomi Ackie", "Max Minghella", "Eddie Marsan", "David Dencik" }, 36.90m, "/images/Clayface.jpg"),
                new FilmSeed("Nightborn", "A mysterious drama about old secrets and shadows from the past.", 92, new DateTime(2026, 1, 9), "IM-18", new[] { "Drama", "Horror" }, new[] { "Seidi Haarla", "Rupert Grint", "Pamela Tola", "Pirkko Saisio" }, 29.90m, "/images/Copilul_Noptii.jpg"),
                new FilmSeed("Craciun Amar", "A touching drama about family, choices, and forgiveness.", 111, new DateTime(2025, 10, 17), "AP-12", new[] { "Drama" }, new[] { "Bárbara Lennie", "Leonardo Sbaraglia", "Aitana Sánchez-Gijón", "Victoria Luengo", "Milena Smit", "Quim Gutiérrez" }, 29.90m, "/images/Craciun_Amar.jpg"),
                new FilmSeed("Primetime", "A captivating dive into the backstage of mass media and justice.", 110, new DateTime(2026, 4, 10), "N-15", new[] { "Action", "Drama" }, new[] { "Bartosz Bielenia", "Magdalena Popławska", "Andrzej Kłak", "Monika Frajczyk" }, 27.90m, "/images/Primetime.jpg"),
                new FilmSeed("Ratiune si Simtire", "A classic tale of love and drama in a spectacular setting.", 131, new DateTime(2026, 3, 6), "AP-12", new[] { "Drama", "Romance" }, new[] { "Daisy Edgar-Jones", "Esmé Creed-Miles", "George MacKay", "Caitríona Balfe", "Frank Dillane", "Fiona Shaw" }, 34.90m, "/images/Ratiune_si_Simtire.jpg"),
                new FilmSeed("Forgotten Island", "An unforgettable animated adventure for all kids and the whole family.", 109, new DateTime(2026, 2, 20), "AG", new[] { "Animation", "Family", "Adventure" }, new[] { "H.E.R.", "Liza Soberano", "Lea Salonga", "Dave Franco", "Jenny Slate", "Manny Jacinto" }, 27.90m, "/images/Insula_Pierduta.jpg"),
                new FilmSeed("Delta Salbatica", "A fascinating documentary about the nature and wildlife of the Danube Delta.", 105, new DateTime(2026, 5, 12), "AG", new[] { "Adventure", "Family" }, new[] { "Medeea Marinescu" }, 28.90m, "/images/Delta_Salbatica.jpg")
            };

            var filmProducts = new List<Product>();
            foreach (var f in films)
            {
                var details = new FilmDetails
                {
                    DurationMinutes = f.Minutes,
                    ReleaseDate = f.Release,
                    AgeRating = f.Rating,
                    OriginalTitle = f.Title,
                    TrailerUrl = "https://example.com/trailers/" + Slug(f.Title)
                };
                foreach (var g in f.Genres)
                    details.FilmGenres.Add(new FilmGenre { Genre = genres[g] });
                for (int i = 0; i < f.Cast.Length; i++)
                    details.CastMembers.Add(new FilmCast { Person = people[f.Cast[i]], BillingOrder = i + 1 });

                filmProducts.Add(new Product
                {
                    Category = catTickets,
                    Title = f.Title,
                    Description = f.Description,
                    Price = f.Price,
                    ImageUrl = f.ImageURL,
                    StockQuantity = 0,
                    FilmDetails = details
                });
            }

            // Non-film products
            Product Item(Category c, string title, string desc, decimal price, int stock, string? imageURL = null) => new Product
            {
                Category = c,
                Title = title,
                Description = desc,
                Price = price,
                StockQuantity = stock,
                ImageUrl = imageURL ?? Img(title, 600, 600)
            };

            var merch = new List<Product>
            {
                Item(catMerch, "Neon Horizons Poster A2", "Large format poster.", 39.90m, 40, "/images/Poster.png"),
                Item(catMerch, "Cinemagic Tote Bag", "Cotton tote bag with the Cinemagic logo.", 44.90m, 50, "/images/totebag.png"),
                Item(catMerch, "Film Reel Mug", "Ceramic mug, 330 ml.", 34.90m, 60, "/images/mug.png"),
                Item(catMerch, "Clapperboard Notebook", "A5 notebook with a clapperboard cover.", 24.90m, 70, "/images/notebook.png"),
                Item(catMerch, "Cinemagic T-Shirt", "Unisex cotton t-shirt.", 59.90m, 30, "/images/t-shirt.png")
            };

            var snacks = new List<Product>
            {
                Item(catSnacks, "Popcorn – Small", "Salted popcorn, small box.", 14.90m, 200, "/images/PopcornS.png"),
                Item(catSnacks, "Popcorn – Medium", "Salted popcorn, medium box.", 19.90m, 200, "/images/PopcornM.png"),
                Item(catSnacks, "Popcorn – Large", "Salted popcorn, large box.", 24.90m, 200, "/images/PopcornL.png"),
                Item(catSnacks, "Nachos with Cheese", "Nachos with warm cheese sauce.", 22.90m, 150, "/images/Nachos.png"),
                Item(catSnacks, "Apă Plată 0.5 L", "Still mineral water.", 7.90m, 300, "/images/apa_plata.png"),
                Item(catSnacks, "Apă Minerală 0.5 L", "Sparkling mineral water.", 7.90m, 300, "/images/apa_minerala.png"),
                Item(catSnacks, "Cola 0.5 L", "Refreshing cola soft drink.", 9.90m, 300, "/images/cola.png"),
                Item(catSnacks, "Cola Zero 0.5 L", "Zero sugar cola soft drink.", 9.90m, 300, "/images/cola_zero.png"),
                Item(catSnacks, "Fanta 0.5 L", "Orange flavored soft drink.", 9.90m, 300, "/images/fanta.png"),
                Item(catSnacks, "Sprite 0.5 L", "Lemon-lime flavored soft drink.", 9.90m, 300, "/images/sprite.png"),
                Item(catSnacks, "Cinema Combo", "Medium popcorn and a soft drink.", 27.90m, 150, "/images/Cinema_Combo.png")
            };

            // Cinemas
            var cinemas = new[]
            {
                new Cinema { Name = "Cinemagic Bucharest", City = "Bucharest", Address = "Bd. Exemplu 10" },
                new Cinema { Name = "Cinemagic Cluj", City = "Cluj-Napoca", Address = "Str. Exemplu 25" },
                new Cinema { Name = "Cinemagic Iasi", City = "Iași", Address = "Str. Exemplu 7" }
            };

            var screenings = scheduleService.BuildScreeningsForRange(
                filmProducts, cinemas, DateTime.Today, daysCount: 30);

            // Delivery and discount codes
            var delivery = new List<DeliveryMethod>
            {
                new DeliveryMethod { Name = "Courier Standard (2-3 days)", Cost = 19.99m },
                new DeliveryMethod { Name = "Courier Express (next day)", Cost = 34.99m },
                new DeliveryMethod { Name = "E-ticket by email", Cost = 0m },
                new DeliveryMethod { Name = "Box-office pickup", Cost = 0m }
            };

            var discounts = new List<DiscountCode>
            {
                new DiscountCode { Code = "WELCOME10", Type = "Percentage", Value = 10m, ExpiresAt = DateTime.Today.AddDays(90), MaxUses = 100, UsedCount = 0 },
                new DiscountCode { Code = "SAVE5", Type = "Fixed", Value = 5m, ExpiresAt = DateTime.Today.AddDays(30), MaxUses = 50, UsedCount = 0 }
            };

            // Demo users
            var admin = new User { Email = "admin@cinemagic.local", FullName = "Admin Cinemagic", Role = "Admin", PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin123!") };
            var customer = new User { Email = "customer@cinemagic.local", FullName = "Test Customer", Role = "Customer", PasswordHash = BCrypt.Net.BCrypt.HashPassword("Customer123!") };
            var address = new Address { User = customer, Street = "Str. Exemplu 12", City = "Bucharest", Phone = "0712345678", IsDefault = true };

            var boughtProduct = snacks[0];

            var demoOrder = new Order
            {
                User = customer,
                DeliveryMethod = delivery[0],
                OrderDate = DateTime.Now.AddDays(-2),
                Status = "Paid",
                ContactEmail = customer.Email,
                ShippingStreet = address.Street,
                ShippingCity = address.City,
                ShippingPhone = address.Phone,
                DeliveryCost = delivery[0].Cost,
                DiscountAmount = 0m,
                StripeSessionId = "cs_test_seed_0001"
            };
            demoOrder.OrderItems.Add(new OrderItem { Product = boughtProduct, Quantity = 1, UnitPrice = boughtProduct.Price });

            var review = new Review { User = customer, Product = boughtProduct, Rating = 5, Comment = "Great snack, fast delivery." };
            var wish = new Wishlist { User = customer, Product = filmProducts[0] };

            // Save to DB
            db.Products.AddRange(filmProducts);
            db.Products.AddRange(merch);
            db.Products.AddRange(snacks);
            db.Screenings.AddRange(screenings);
            db.DeliveryMethods.AddRange(delivery);
            db.DiscountCodes.AddRange(discounts);
            db.Users.AddRange(admin, customer);
            db.Addresses.Add(address);
            db.Orders.Add(demoOrder);
            db.Reviews.Add(review);
            db.Wishlists.Add(wish);
            db.SaveChanges();
        }

        private static string Slug(string s) =>
            new string(s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');

        private static string Img(string title, int w, int h) =>
            $"https://picsum.photos/seed/{Slug(title)}/{w}/{h}";
    }
}
