package au.com.riviana.rivianaserver.api.web.dtoModels;

import jakarta.validation.constraints.NotBlank;

public record PoseDto(
        @NotBlank String scene,
        float posX,
        float posY,
        float posZ,
        float yawDegrees,
        Integer hpCurrent) {
}
