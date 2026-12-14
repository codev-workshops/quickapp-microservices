using System.Text.Json.Serialization;

namespace Shared.Contracts.DTOs;

public record CreateOrderItemRequest(
    int ProductId,
    string ProductName,
    decimal UnitPrice,
    int Quantity,
    decimal Discount = 0m
);

public record CreateOrderRequest(
    int CustomerId,
    string? Comments,
    decimal Discount,
    List<CreateOrderItemRequest> Items
);

public record OrderItemResponse(
    int Id,
    int ProductId,
    string ProductName,
    decimal UnitPrice,
    int Quantity,
    decimal Discount,
    decimal LineTotal
);

public record OrderResponse(
    int Id,
    int CustomerId,
    OrderStatus Status,
    decimal Discount,
    decimal TotalAmount,
    string? Comments,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    List<OrderItemResponse> Items
);

public record UpdateOrderStatusRequest(
    [property: JsonRequired] OrderStatus Status,
    string? Reason = null
);

public record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages
);

public record ApiErrorResponse(
    string Code,
    string Message,
    int StatusCode,
    Dictionary<string, string[]>? Errors = null,
    string? TraceId = null
);
