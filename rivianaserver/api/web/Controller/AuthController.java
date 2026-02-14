package au.com.riviana.rivianaserver.api.web.Controller;

import java.util.UUID;

import com.fasterxml.jackson.annotation.JsonProperty;

import org.springframework.http.HttpStatus;
import org.springframework.http.ResponseEntity;
import org.springframework.security.crypto.password.PasswordEncoder;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestBody;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RestController;
import org.springframework.web.server.ResponseStatusException;

import au.com.riviana.rivianaserver.api.txn.repository.AccountRepository;
import au.com.riviana.rivianaserver.api.web.dtoModels.AccountPublic;
import au.com.riviana.rivianaserver.api.web.dtoModels.RegisterRequest;
import au.com.riviana.rivianaserver.service.AccountService;
import au.com.riviana.rivianaserver.service.JwtService;
import au.com.riviana.rivianaserver.service.RefreshTokenService;
import lombok.RequiredArgsConstructor;

@RestController
@RequestMapping("/auth")
@RequiredArgsConstructor
public class AuthController {

  private final AccountRepository accounts;
  private final AccountService accountService;
  private final PasswordEncoder encoder;
  private final JwtService jwt;
  private final RefreshTokenService refreshTokenService;

  public record LoginRequest(
      @JsonProperty("username") String username,
      @JsonProperty("password") String password) {
  }

  public record LoginResponse(
      @JsonProperty("accessToken") String accessToken,
      @JsonProperty("refreshToken") String refreshToken,
      @JsonProperty("accessExpiresInSeconds") long accessExpiresInSeconds,
      @JsonProperty("accountId") UUID accountId,
      @JsonProperty("username") String username) {
  }

  public record RefreshRequest(
      @JsonProperty("refreshToken") String refreshToken) {
  }

  public record RefreshResponse(
      @JsonProperty("accessToken") String accessToken,
      @JsonProperty("refreshToken") String refreshToken,
      @JsonProperty("accessExpiresInSeconds") long accessExpiresInSeconds) {
  }

  @PostMapping("/login")
  public LoginResponse login(@RequestBody LoginRequest req) {
    var acc = accounts.findByUsernameIgnoreCase(req.username())
        .orElseThrow(() -> new ResponseStatusException(HttpStatus.UNAUTHORIZED, "Bad credentials"));

    if (acc.getPasswordHash() == null || !encoder.matches(req.password(), acc.getPasswordHash()))
      throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, "Bad credentials");

    acc.setLastLoginUtc(java.time.OffsetDateTime.now(java.time.ZoneOffset.UTC));
    accounts.save(acc);

    var access = jwt.generate(acc.getAccountId(), acc.getUsername());
    var refresh = refreshTokenService.issue(acc.getAccountId());

    return new LoginResponse(
        access,
        refresh,
        jwt.getAccessTtlSeconds(),
        acc.getAccountId(),
        acc.getUsername());
  }

  @PostMapping("/refresh")
  public RefreshResponse refresh(@RequestBody RefreshRequest req) {
    UUID accountId = refreshTokenService.validateAndGetAccountId(req.refreshToken());
    if (accountId == null) {
      throw new RuntimeException("refresh token was not able to find a valid accountId");
    }

    // If you want the username in the JWT claim, look it up:
    var username = accounts.findById(accountId)
        .map(a -> a.getUsername())
        .orElse(null);

    var newAccess = jwt.generate(accountId, username);
    var newRefresh = refreshTokenService.rotate(req.refreshToken());

    return new RefreshResponse(newAccess, newRefresh, jwt.getAccessTtlSeconds());
  }

  @PostMapping("/register")
  public ResponseEntity<AccountPublic> register(@RequestBody RegisterRequest req) {
    var pub = accountService.register(req);
    return ResponseEntity.status(HttpStatus.CREATED).body(pub);
  }
}
