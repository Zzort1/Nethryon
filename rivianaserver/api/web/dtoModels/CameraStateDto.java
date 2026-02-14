package au.com.riviana.rivianaserver.api.web.dtoModels;

public record CameraStateDto(
    float posX, float posY, float posZ,
    float rotX, float rotY, float rotZ, float rotW,
    float fov
) {}
