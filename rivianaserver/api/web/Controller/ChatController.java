package au.com.riviana.rivianaserver.api.web.Controller;

import au.com.riviana.rivianaserver.api.web.dtoModels.ChatAuditDto;
import au.com.riviana.rivianaserver.service.ChatAuditService;
import lombok.RequiredArgsConstructor;
import org.springframework.http.HttpStatus;
import org.springframework.security.core.Authentication;
import org.springframework.web.bind.annotation.*;
import org.springframework.web.server.ResponseStatusException;

@RestController
@RequestMapping("/chat")
@RequiredArgsConstructor
public class ChatController {

  private final ChatAuditService chatAuditService;

  @PostMapping("/audit")
  @ResponseStatus(HttpStatus.NO_CONTENT)
  public void audit(@RequestBody ChatAuditDto dto, Authentication auth) {
    assertServerOrService(auth);
    chatAuditService.ingest(dto);
  }

  /** Allow backend calls authenticated via ROLE_SERVICE or ROLE_SERVER */
  private static void assertServerOrService(Authentication auth) {
    if (auth == null || auth.getAuthorities() == null)
      throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, "Unauthorized");

    boolean ok = auth.getAuthorities().stream().anyMatch(a -> {
      String role = a.getAuthority();
      return "ROLE_SERVICE".equals(role) || "ROLE_SERVER".equals(role);
    });

    if (!ok)
      throw new ResponseStatusException(HttpStatus.FORBIDDEN, "Server auth required");
  }
}
