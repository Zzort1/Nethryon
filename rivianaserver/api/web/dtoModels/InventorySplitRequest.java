package au.com.riviana.rivianaserver.api.web.dtoModels;

public record InventorySplitRequest(
    String containerCode,
    long fromPositionId,
    long toPositionId,
    long amount
) {
}
