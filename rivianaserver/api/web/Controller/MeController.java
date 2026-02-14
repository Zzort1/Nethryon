package au.com.riviana.rivianaserver.api.web.Controller;

import java.util.List;
import java.util.UUID;

import org.springframework.security.access.prepost.PreAuthorize;
import org.springframework.security.core.Authentication;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.RestController;

import au.com.riviana.rivianaserver.api.txn.repository.CharacterRepository;
import au.com.riviana.rivianaserver.api.web.dtoModels.CharacterSummaryDto;
import lombok.RequiredArgsConstructor;

@RestController
@RequiredArgsConstructor
public class MeController {

  private final CharacterRepository characters;

  @GetMapping("/me/characters")
  @PreAuthorize("!hasRole('SERVER')")
  public List<CharacterSummaryDto> myCharacters(Authentication auth) {
    var accountId = UUID.fromString(auth.getName());
    return characters.findAllByAccountId(accountId).stream()
        .map(c -> new CharacterSummaryDto(
            c.getCharacterId(),
            c.getName(),
            c.getLevel(),
            c.getXp(),
            c.getScene()
        ))
        .toList();
  }
}
