package au.com.riviana.rivianaserver.api.web.dtoModels;

public record EquipRequest(
    long fromBagPositionId,
    int equipSlotId
) {
}
