package au.com.riviana.rivianaserver.api.web.Controller;

import au.com.riviana.rivianaserver.api.txn.repository.CharacterRepository;
import au.com.riviana.rivianaserver.api.web.dtoModels.WalletBalanceDto;
import au.com.riviana.rivianaserver.api.web.dtoModels.WalletLedgerDto;
import au.com.riviana.rivianaserver.api.web.dtoModels.WalletMutationRequest;
import au.com.riviana.rivianaserver.service.WalletService;
import jakarta.transaction.Transactional;
import lombok.RequiredArgsConstructor;
import org.springframework.http.HttpStatus;
import org.springframework.security.access.prepost.PreAuthorize;
import org.springframework.security.core.Authentication;
import org.springframework.web.bind.annotation.*;
import org.springframework.web.server.ResponseStatusException;

import java.util.List;
import java.util.UUID;

@RestController
@RequestMapping("/characters/{id}/wallet")
@RequiredArgsConstructor
public class WalletController {

  private final CharacterRepository characters;
  private final WalletService walletService;

  /** Wallet read: owner or service/server. */
  @GetMapping
  @Transactional(Transactional.TxType.SUPPORTS)
  public List<WalletBalanceDto> getWallet(@PathVariable("id") UUID characterId, Authentication auth) {
    assertOwnerOrServer(characterId, auth);
    return walletService.getWallet(characterId);
  }

  /** Wallet ledger read: owner or service/server. */
  @GetMapping("/ledger")
  @Transactional(Transactional.TxType.SUPPORTS)
  public List<WalletLedgerDto> ledger(
      @PathVariable("id") UUID characterId,
      @RequestParam(value = "limit", defaultValue = "100") int limit,
      Authentication auth) {
    assertOwnerOrServer(characterId, auth);
    return walletService.getLedger(characterId, limit);
  }

  /**
   * Add currency. Service/server-only (do not expose to regular players).
   */
  @PostMapping("/add")
  @PreAuthorize("hasAnyRole('SERVICE','SERVER')")
  @ResponseStatus(HttpStatus.NO_CONTENT)
  @Transactional
  public void add(
      @PathVariable("id") UUID characterId,
      @RequestBody WalletMutationRequest req,
      Authentication auth) {
    // Service/server token already required; still allow in case you later broaden it.
    assertOwnerOrServer(characterId, auth);

    walletService.add(characterId, req.currencyItemId(), req.amount(), req.reasonCode(), req.refId());
  }

  /**
   * Spend currency. Service/server-only (do not expose to regular players).
   */
  @PostMapping("/spend")
  @PreAuthorize("hasAnyRole('SERVICE','SERVER')")
  @ResponseStatus(HttpStatus.NO_CONTENT)
  @Transactional
  public void spend(
      @PathVariable("id") UUID characterId,
      @RequestBody WalletMutationRequest req,
      Authentication auth) {
    assertOwnerOrServer(characterId, auth);
    walletService.spend(characterId, req.currencyItemId(), req.amount(), req.reasonCode(), req.refId());
  }

  // ===================== Authz helper (copied from CharacterController) =====================

  private void assertOwnerOrServer(UUID characterId, Authentication auth) {
    if (auth == null)
      throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, "Unauthorized");

    if (isServiceRequest(auth))
      return;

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

  /** Allow backend calls authenticated via ROLE_SERVICE or ROLE_SERVER */
  private boolean isServiceRequest(Authentication auth) {
    if (auth == null || auth.getAuthorities() == null)
      return false;
    return auth.getAuthorities().stream().anyMatch(a -> {
      var role = a.getAuthority();
      return "ROLE_SERVICE".equals(role) || "ROLE_SERVER".equals(role);
    });
  }
}
