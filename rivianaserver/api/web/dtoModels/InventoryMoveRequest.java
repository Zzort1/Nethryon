package au.com.riviana.rivianaserver.api.web.dtoModels;

public record InventoryMoveRequest(
    String containerCode,
    long fromPositionId,
    long toPositionId
) {
}
