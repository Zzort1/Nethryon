package au.com.riviana.rivianaserver.api.web.dtoModels;

import jakarta.validation.constraints.NotBlank;

public record CorpseDto(
    @NotBlank String scene,
    float posX, float posY, float posZ,
    float rotX, float rotY, float rotZ, float rotW,
    float poseNormalized
) {}