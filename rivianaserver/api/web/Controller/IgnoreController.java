package au.com.riviana.rivianaserver.api.web.Controller;

import java.util.UUID;

import org.springframework.http.HttpStatus;
import org.springframework.security.access.prepost.PreAuthorize;
import org.springframework.security.core.Authentication;
import org.springframework.web.bind.annotation.DeleteMapping;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestBody;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.ResponseStatus;
import org.springframework.web.bind.annotation.RestController;
import org.springframework.web.server.ResponseStatusException;

import au.com.riviana.rivianaserver.api.web.dtoModels.IgnoreCharacterRequest;
import au.com.riviana.rivianaserver.api.web.dtoModels.IgnoredCharactersResponse;
import au.com.riviana.rivianaserver.service.AccountIgnoreService;
import lombok.RequiredArgsConstructor;

@RestController
@RequestMapping("/me/ignores")
@RequiredArgsConstructor
public class IgnoreController {

  private final AccountIgnoreService accountIgnoreService;

  @GetMapping
  @PreAuthorize("!hasRole('SERVER')")
  public IgnoredCharactersResponse list(Authentication auth) {
    var accountId = parseAccountId(auth);
    return accountIgnoreService.list(accountId);
  }

  @PostMapping
  @ResponseStatus(HttpStatus.NO_CONTENT)
  @PreAuthorize("!hasRole('SERVER')")
  public void ignore(Authentication auth, @RequestBody IgnoreCharacterRequest request) {
    var accountId = parseAccountId(auth);
    accountIgnoreService.ignoreCharacter(accountId, request.targetCharacterName());
  }

  @DeleteMapping
  @ResponseStatus(HttpStatus.NO_CONTENT)
  @PreAuthorize("!hasRole('SERVER')")
  public void unignore(Authentication auth, @RequestBody IgnoreCharacterRequest request) {
    var accountId = parseAccountId(auth);
    accountIgnoreService.unignoreCharacter(accountId, request.targetCharacterName());
  }

  private UUID parseAccountId(Authentication auth) {
    if (auth == null) {
      throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, "Unauthorized");
    }
    try {
      return UUID.fromString(auth.getName());
    } catch (Exception e) {
      throw new ResponseStatusException(HttpStatus.FORBIDDEN, "Player auth required");
    }
  }
}
