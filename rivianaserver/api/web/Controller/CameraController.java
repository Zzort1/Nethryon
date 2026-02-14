package au.com.riviana.rivianaserver.api.web.Controller;

import au.com.riviana.rivianaserver.api.txn.repository.CameraStateRepository;
import au.com.riviana.rivianaserver.api.txn.repository.CharacterRepository;
import au.com.riviana.rivianaserver.api.web.dtoModels.CameraStateDto;
import lombok.RequiredArgsConstructor;
import org.springframework.http.HttpStatus;
import org.springframework.http.ResponseEntity;
import org.springframework.security.core.Authentication;
import org.springframework.web.bind.annotation.*;
import org.springframework.web.server.ResponseStatusException;

import java.util.UUID;

@RestController
@RequiredArgsConstructor
@RequestMapping("/characters")
public class CameraController {

  private final CameraStateRepository repo;
  private final CharacterRepository characters;

  @GetMapping("/{id}/camera")
  public ResponseEntity<CameraStateDto> get(@PathVariable("id") String id, Authentication auth) {
    var charId = parseUuid(id);
    assertOwnerOrServer(charId, auth);

    var row = repo.findById(id).orElse(null);
    if (row == null) {
      return ResponseEntity.notFound().build(); // Unity expects 404 => none saved
    }

    var dto = new CameraStateDto(
        row.getPosX(), row.getPosY(), row.getPosZ(),
        row.getRotX(), row.getRotY(), row.getRotZ(), row.getRotW(),
        row.getFov()
    );

    return ResponseEntity.ok(dto);
  }

  @PostMapping("/{id}/camera")
  @ResponseStatus(HttpStatus.NO_CONTENT)
  public void post(@PathVariable("id") String id, @RequestBody CameraStateDto dto, Authentication auth) {
    var charId = parseUuid(id);
    assertOwnerOrServer(charId, auth);

    var row = repo.findById(id).orElse(new au.com.riviana.rivianaserver.api.txn.entities.CameraStateRow());
    row.setCharacterId(id);

    row.setPosX(dto.posX());
    row.setPosY(dto.posY());
    row.setPosZ(dto.posZ());

    row.setRotX(dto.rotX());
    row.setRotY(dto.rotY());
    row.setRotZ(dto.rotZ());
    row.setRotW(dto.rotW());

    row.setFov(dto.fov());

    repo.save(row);
  }

  private UUID parseUuid(String id) {
    try {
      return UUID.fromString(id);
    } catch (Exception e) {
      throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "Invalid character id: " + id);
    }
  }

  private void assertOwnerOrServer(UUID characterId, Authentication auth) {
    if (auth == null) throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, "Unauthorized");

    boolean isServer = auth.getAuthorities() != null &&
        auth.getAuthorities().stream().anyMatch(a -> "ROLE_SERVER".equals(a.getAuthority()));
    if (isServer) return;

    UUID accId;
    try {
      accId = UUID.fromString(auth.getName());
    } catch (Exception e) {
      throw new ResponseStatusException(HttpStatus.FORBIDDEN, "Player auth required");
    }

    var c = characters.findById(characterId)
        .orElseThrow(() -> new ResponseStatusException(HttpStatus.NOT_FOUND, "character not found"));

    if (!accId.equals(c.getAccountId())) {
      throw new ResponseStatusException(HttpStatus.FORBIDDEN, "Not your character");
    }
  }
}
