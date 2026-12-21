using Microsoft.EntityFrameworkCore;
using ProductionTracker.Api.Common;
using ProductionTracker.Domain.Entities;
using ProductionTracker.Infrastructure;

namespace ProductionTracker.Api.Sales;

// Müşteri uçları: giriş yapan herkes müşteri ekleyip listeleyebilir.
public static class CustomerEndpoints
{
    public record CustomerRequest(string Name, string? Email);
    public record CustomerResponse(int Id, string Name, string? Email);

    public static void MapCustomerEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/customers").RequireAuthorization();

        g.MapGet("/", async (AppDbContext db) =>
            Results.Ok(await db.Customers.AsNoTracking().OrderBy(c => c.Id)
                .Select(c => new CustomerResponse(c.Id, c.Name, c.Email)).ToListAsync()));

        g.MapPost("/", Create);
    }

    private static async Task<IResult> Create(CustomerRequest req, AppDbContext db, HttpContext http)
    {
        var errors = new ErrorBag().NotEmpty("name", req.Name);
        if (!string.IsNullOrWhiteSpace(req.Email) && (!req.Email.Contains('@') || req.Email.Length > 200))
            errors.Add("email", "Geçerli bir e-posta adresi olmalı.");
        if (errors.HasErrors) return errors.ToResult();

        var customer = new Customer { Name = req.Name.Trim(), Email = string.IsNullOrWhiteSpace(req.Email) ? null : req.Email.Trim() };
        db.Customers.Add(customer);
        db.AddAudit(http, "customer_created");

        return await db.TrySaveAsync()
            ?? Results.Created($"/customers/{customer.Id}", new CustomerResponse(customer.Id, customer.Name, customer.Email));
    }
}
