using Microsoft.EntityFrameworkCore;

namespace Gears.Data.Tests;

/// <summary>
/// Storing and reloading entities with relationships: one-to-many graphs, required (cascading)
/// and optional relationships, many-to-many, owned types, conversions and unique indexes -
/// through both a single data source and the provider (a fresh context per call, so graphs
/// cross context boundaries the way application code uses them).
/// </summary>
public abstract class RelationshipTestsBase : ProviderSuite
{
    private static Customer NewCustomer(string name = "Ada")
        => new()
        {
            Name = name,
            Email = $"{name.ToLowerInvariant()}-{Guid.NewGuid():N}@example.com",
            Tier = CustomerTier.Gold,
            ExternalRef = Key.NewKey(),
            Orders =
            [
                new Order
                {
                    Status = OrderStatus.Placed,
                    Total = 30m,
                    Lines =
                    [
                        new OrderLine { Sku = "A-1", Quantity = 1, UnitPrice = 10m },
                        new OrderLine { Sku = "B-2", Quantity = 2, UnitPrice = 10m }
                    ]
                },
                new Order
                {
                    Status = OrderStatus.Draft,
                    Total = 5m,
                    Lines = [new OrderLine { Sku = "C-3", Quantity = 1, UnitPrice = 5m }]
                }
            ]
        };

    private Customer LoadCustomer(Key id)
        => Host.Provider.Find<Customer>(q => q
                .Include(c => c.Orders)
                .ThenInclude(o => o.Lines)
                .FirstOrDefault(c => c.Id == id))
            ?? throw new Xunit.Sdk.XunitException($"Customer {id} was not found.");

    [Fact]
    public void InsertGraph_PersistsEveryLevel()
    {
        Assert.SkipUnless(Host.SupportsNavigations, "The provider doesn't store navigations between records.");
        var customer = Host.Provider.Insert(NewCustomer());

        var loaded = LoadCustomer(customer.Id);
        Assert.Equal(2, loaded.Orders.Count);
        Assert.Equal(3, loaded.Orders.Sum(o => o.Lines.Count));
        Assert.All(loaded.Orders, o => Assert.Same(loaded, o.Customer));
        Assert.All(loaded.Orders.SelectMany(o => o.Lines), l => Assert.NotNull(l.Order));
    }

    [Fact]
    public void Conversions_And_KeyColumns_RoundTrip()
    {
        var customer = NewCustomer();
        Host.Provider.Insert(customer);

        var loaded = Host.Provider.Fetch<Customer>(customer.Id);
        Assert.Equal(CustomerTier.Gold, loaded.Tier);
        Assert.Equal(customer.ExternalRef, loaded.ExternalRef);
        Assert.Equal(customer.Name, loaded.Name);
    }

    [Fact]
    public void AddChild_ToParentLoadedInAnotherContext()
    {
        Assert.SkipUnless(Host.SupportsNavigations, "The provider doesn't store navigations between records.");
        var customer = Host.Provider.Insert(new Customer { Name = "Lin", Email = "lin@example.com" });
        var detached = Host.Provider.Fetch<Customer>(customer.Id);

        Host.Provider.Insert(new Order { Customer = detached, Total = 12m });

        var loaded = LoadCustomer(customer.Id);
        Assert.Single(loaded.Orders);
        Assert.Single(Host.Provider.Find<Customer>(q => q.ToList()));
    }

    [Fact]
    public void UpdateDetachedGraph_ModifiesAndAddsChildren()
    {
        Assert.SkipUnless(Host.SupportsNavigations, "The provider doesn't store navigations between records.");
        var customer = Host.Provider.Insert(NewCustomer());
        var detached = LoadCustomer(customer.Id);

        detached.Name = "Ada Lovelace";
        detached.Orders[0].Total = 99m;
        detached.Orders.Add(new Order { Status = OrderStatus.Draft, Total = 1m });
        Host.Provider.Update(detached);

        var loaded = LoadCustomer(customer.Id);
        Assert.Equal("Ada Lovelace", loaded.Name);
        Assert.Equal(3, loaded.Orders.Count);
        Assert.Contains(loaded.Orders, o => o.Total == 99m);
    }

    [Fact]
    public void DeleteParent_OfRequiredRelationship_CascadesToChildren()
    {
        Assert.SkipUnless(Host.SupportsNavigations, "The provider doesn't store navigations between records.");
        Assert.SkipUnless(Host.CascadesDeletesInDatabase, "The database doesn't enforce cascade deletes.");
        var customer = Host.Provider.Insert(NewCustomer());
        var order = LoadCustomer(customer.Id).Orders.Single(o => o.Lines.Count == 2);

        Host.Provider.Delete<Order>(order.Id);

        Assert.Single(Host.Provider.Find<Order>(q => q.ToList()));
        Assert.Equal(["C-3"], Host.Provider.Find<OrderLine>(q => q.Select(l => l).ToList()).Select(l => l.Sku));
    }

    [Fact]
    public void DeleteParent_OfOptionalRelationship_KeepsChildren()
    {
        Assert.SkipUnless(Host.SupportsNavigations, "The provider doesn't store navigations between records.");
        Assert.SkipUnless(Host.SupportsDetachingDependents, "The provider can't update referenced dependents' foreign keys.");
        var customer = Host.Provider.Insert(NewCustomer());

        using (var db = Host.OpenDataSource())
        {
            var tracked = db.Query<Customer>(q => q.Include(c => c.Orders).First(c => c.Id == customer.Id))!;
            db.Delete(tracked);
        }

        Assert.Empty(Host.Provider.Find<Customer>(q => q.ToList()));
        var orders = Host.Provider.Find<Order>(q => q.Include(o => o.Customer).ToList()).ToList();
        Assert.Equal(2, orders.Count);
        Assert.All(orders, o => Assert.Null(o.Customer));
    }

    [Fact]
    public void ManyToMany_InsertAndReloadFromBothSides()
    {
        Assert.SkipUnless(Host.SupportsNavigations, "The provider doesn't store navigations between records.");
        var math = new Course { Code = "MATH-101", Title = "Calculus" };
        var art = new Course { Code = "ART-101", Title = "Drawing" };
        var student = new Student { Name = "Sam", Courses = [math, art] };
        Host.Provider.Insert(student);

        var loadedStudent = Host.Provider.Find<Student>(q => q.Include(s => s.Courses).First(s => s.Id == student.Id))!;
        Assert.Equal(["ART-101", "MATH-101"], loadedStudent.Courses.Select(c => c.Code).Order());

        var loadedCourse = Host.Provider.Find<Course>(q => q.Include(c => c.Students).First(c => c.Code == "MATH-101"))!;
        Assert.Equal("Sam", Assert.Single(loadedCourse.Students).Name);
    }

    [Fact]
    public void ManyToMany_LinkExistingEntitiesAcrossContexts()
    {
        Assert.SkipUnless(Host.SupportsNavigations, "The provider doesn't store navigations between records.");
        var course = Host.Provider.Insert(new Course { Code = "CS-101", Title = "Programming" });
        var detachedCourse = Host.Provider.Fetch<Course>(course.Id);

        Host.Provider.Insert(new Student { Name = "Kai", Courses = [detachedCourse] });
        Host.Provider.Insert(new Student { Name = "Noor", Courses = [detachedCourse] });

        var loaded = Host.Provider.Find<Course>(q => q.Include(c => c.Students).First(c => c.Id == course.Id))!;
        Assert.Equal(["Kai", "Noor"], loaded.Students.Select(s => s.Name).Order());
        Assert.Single(Host.Provider.Find<Course>(q => q.ToList()));
    }

    [Fact]
    public void OwnedTypes_RoundTrip()
    {
        var person = new Person
        {
            Name = "Rae",
            HomeAddress = new Address { Street = "1 Main St", City = "Springfield", PostalCode = "12345" },
            Phones = [new PhoneNumber { Kind = "mobile", Number = "555-0100" }, new PhoneNumber { Kind = "work", Number = "555-0199" }],
#if NET10_0_OR_GREATER
            Tags = ["vip", "early-adopter"],
#endif
        };
        Host.Provider.Insert(person);

        var loaded = Host.Provider.Fetch<Person>(person.Id);
        Assert.Equal("Springfield", loaded.HomeAddress.City);
        Assert.Equal(["555-0100", "555-0199"], loaded.Phones.Select(p => p.Number).Order());
#if NET10_0_OR_GREATER
        Assert.Equal(["early-adopter", "vip"], loaded.Tags.Order());
#endif
    }

    [Fact]
    public void UniqueIndex_Violation_Throws()
    {
        Assert.SkipUnless(Host.EnforcesUniqueIndexes, "The provider doesn't enforce unique indexes.");
        Host.Provider.Insert(new Customer { Name = "One", Email = "same@example.com" });
        Assert.ThrowsAny<Exception>(() => Host.Provider.Insert(new Customer { Name = "Two", Email = "same@example.com" }));
        Assert.Single(Host.Provider.Find<Customer>(q => q.ToList()));
    }
}
