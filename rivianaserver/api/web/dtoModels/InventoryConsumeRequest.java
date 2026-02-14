package au.com.riviana.rivianaserver.api.web.dtoModels;

public record InventoryConsumeRequest(
    String containerCode,
    long positionId,
    long amount
) {
}
