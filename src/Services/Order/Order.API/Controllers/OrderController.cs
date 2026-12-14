using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Order.Domain.Entities;
using Order.Infrastructure.Data;
using Shared.Contracts.DTOs;

namespace Order.API.Controllers;

[ApiController]
[Route("orders")]
[Produces("application/json")]
public class OrderController : ControllerBase
{
    private readonly OrderDbContext _dbContext;
    private readonly ILogger<OrderController> _logger;

    public OrderController(OrderDbContext dbContext, ILogger<OrderController> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<OrderResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<OrderResponse>>> GetAll(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] int? customerId = null,
        CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = _dbContext.Orders
            .AsNoTracking()
            .Include(o => o.Items)
            .AsQueryable();

        if (customerId.HasValue)
        {
            query = query.Where(o => o.CustomerId == customerId.Value);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)pageSize);

        var orders = await query
            .OrderByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var result = new PagedResult<OrderResponse>(
            orders.Select(MapToResponse).ToList(),
            page,
            pageSize,
            totalCount,
            totalPages);

        return Ok(result);
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(OrderResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderResponse>> GetById(int id, CancellationToken cancellationToken = default)
    {
        var order = await _dbContext.Orders
            .AsNoTracking()
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

        if (order is null)
        {
            return NotFound(new ApiErrorResponse(
                Code: "ORDER_NOT_FOUND",
                Message: $"Order {id} was not found.",
                StatusCode: StatusCodes.Status404NotFound,
                Errors: null,
                TraceId: HttpContext.TraceIdentifier));
        }

        return Ok(MapToResponse(order));
    }

    [HttpPost]
    [ProducesResponseType(typeof(OrderResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<OrderResponse>> Create(
        [FromBody] CreateOrderRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            return BadRequest(new ApiErrorResponse(
                Code: "VALIDATION_ERROR",
                Message: "Request body is required.",
                StatusCode: StatusCodes.Status400BadRequest,
                Errors: new Dictionary<string, string[]> { ["body"] = ["Request body cannot be null."] },
                TraceId: HttpContext.TraceIdentifier));
        }

        var validationErrors = ValidateCreateRequest(request);
        if (validationErrors.Count > 0)
        {
            return BadRequest(new ApiErrorResponse(
                Code: "VALIDATION_ERROR",
                Message: "One or more validation errors occurred.",
                StatusCode: StatusCodes.Status400BadRequest,
                Errors: validationErrors,
                TraceId: HttpContext.TraceIdentifier));
        }

        var now = DateTime.UtcNow;
        var items = request.Items.Select(item =>
        {
            var unitPrice = Math.Round(item.UnitPrice, 2, MidpointRounding.AwayFromZero);
            var itemDiscount = Math.Round(item.Discount, 2, MidpointRounding.AwayFromZero);
            var lineTotal = Math.Round(Math.Max(0m, (unitPrice * item.Quantity) - itemDiscount), 2, MidpointRounding.AwayFromZero);
            return new OrderItemEntity
            {
                ProductId = item.ProductId,
                ProductName = item.ProductName.Trim(),
                UnitPrice = unitPrice,
                Quantity = item.Quantity,
                Discount = itemDiscount,
                LineTotal = lineTotal
            };
        }).ToList();

        var orderDiscount = Math.Round(request.Discount, 2, MidpointRounding.AwayFromZero);
        var totalAmount = Math.Round(Math.Max(0m, items.Sum(i => i.LineTotal) - orderDiscount), 2, MidpointRounding.AwayFromZero);

        var entity = new OrderEntity
        {
            CustomerId = request.CustomerId,
            Status = OrderStatus.Pending.ToString(),
            Discount = orderDiscount,
            TotalAmount = totalAmount,
            Comments = request.Comments,
            CreatedAt = now,
            Items = items
        };

        _dbContext.Orders.Add(entity);
        await _dbContext.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Created order {OrderId} for customer {CustomerId} total {TotalAmount}",
            entity.Id, entity.CustomerId, entity.TotalAmount);

        var response = MapToResponse(entity);
        return CreatedAtAction(nameof(GetById), new { id = entity.Id }, response);
    }

    [HttpPut("{id:int}/status")]
    [ProducesResponseType(typeof(OrderResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderResponse>> UpdateStatus(
        int id,
        [FromBody] UpdateOrderStatusRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (request is null || !Enum.IsDefined(typeof(OrderStatus), request.Status))
        {
            return BadRequest(new ApiErrorResponse(
                Code: "VALIDATION_ERROR",
                Message: "A valid order status is required.",
                StatusCode: StatusCodes.Status400BadRequest,
                Errors: new Dictionary<string, string[]> { ["status"] = ["Invalid order status value."] },
                TraceId: HttpContext.TraceIdentifier));
        }

        var order = await _dbContext.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

        if (order is null)
        {
            return NotFound(new ApiErrorResponse(
                Code: "ORDER_NOT_FOUND",
                Message: $"Order {id} was not found.",
                StatusCode: StatusCodes.Status404NotFound,
                Errors: null,
                TraceId: HttpContext.TraceIdentifier));
        }

        order.Status = request.Status.ToString();
        order.UpdatedAt = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(request.Reason))
        {
            order.Comments = string.IsNullOrWhiteSpace(order.Comments)
                ? request.Reason
                : $"{order.Comments} | {request.Reason}";
        }

        await _dbContext.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Updated order {OrderId} status to {Status}", order.Id, order.Status);

        return Ok(MapToResponse(order));
    }

    private static Dictionary<string, string[]> ValidateCreateRequest(CreateOrderRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.CustomerId <= 0)
        {
            errors["customerId"] = ["CustomerId must be greater than 0."];
        }

        if (request.Discount < 0)
        {
            errors["discount"] = ["Discount cannot be negative."];
        }

        if (request.Items is null || request.Items.Count == 0)
        {
            errors["items"] = ["At least one order item is required."];
        }
        else
        {
            for (var i = 0; i < request.Items.Count; i++)
            {
                var item = request.Items[i];
                var itemErrors = new List<string>();
                if (item.ProductId <= 0) itemErrors.Add("ProductId must be greater than 0.");
                if (string.IsNullOrWhiteSpace(item.ProductName)) itemErrors.Add("ProductName is required.");
                if (item.UnitPrice <= 0) itemErrors.Add("UnitPrice must be greater than 0.");
                if (item.Quantity <= 0) itemErrors.Add("Quantity must be greater than 0.");
                if (item.Discount < 0) itemErrors.Add("Discount cannot be negative.");

                if (itemErrors.Count > 0)
                {
                    errors[$"items[{i}]"] = itemErrors.ToArray();
                }
            }
        }

        return errors;
    }

    private static OrderResponse MapToResponse(OrderEntity entity)
    {
        var status = Enum.TryParse<OrderStatus>(entity.Status, ignoreCase: true, out var parsed)
            ? parsed
            : OrderStatus.Pending;

        return new OrderResponse(
            Id: entity.Id,
            CustomerId: entity.CustomerId,
            Status: status,
            Discount: entity.Discount,
            TotalAmount: entity.TotalAmount,
            Comments: entity.Comments,
            CreatedAt: entity.CreatedAt,
            UpdatedAt: entity.UpdatedAt,
            Items: entity.Items
                .OrderBy(i => i.Id)
                .Select(i => new OrderItemResponse(
                    Id: i.Id,
                    ProductId: i.ProductId,
                    ProductName: i.ProductName,
                    UnitPrice: i.UnitPrice,
                    Quantity: i.Quantity,
                    Discount: i.Discount,
                    LineTotal: i.LineTotal))
                .ToList());
    }
}
