package au.com.riviana.rivianaserver.api.web.dtoModels;

import java.util.List;

public record InventoryPageDto(
    String containerCode,
    long limit,
    Long afterPositionId,
    Long nextAfterPositionId,
    List<InventoryItemDto> items
) {
}
