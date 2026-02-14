package au.com.riviana.rivianaserver.service;

import java.math.BigDecimal;
import java.time.OffsetDateTime;
import java.util.UUID;

import org.springframework.dao.DuplicateKeyException;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import au.com.riviana.rivianaserver.api.txn.entities.PlayerCharacter;
import au.com.riviana.rivianaserver.api.txn.repository.CharacterRepository;
import au.com.riviana.rivianaserver.api.web.dtoModels.CharacterSummaryDto;
import au.com.riviana.rivianaserver.api.web.dtoModels.CreateCharacterRequest;
import lombok.RequiredArgsConstructor;

@Service
@RequiredArgsConstructor
public class CharacterService {
  private final CharacterRepository chars;
  private final WalletService walletService;
  private final InventoryService inventoryService;

  @Transactional(readOnly = true)
  public PlayerCharacter getById(UUID characterId) {
    return chars.findById(characterId).orElse(null);
  }

  @Transactional
  public CharacterSummaryDto create(UUID accountId, CreateCharacterRequest req) {
    String name = req.name().trim();
    if (name.length() < 3 || name.length() > 24) throw new IllegalArgumentException("Name length 3–24");
    if (chars.existsByNameIgnoreCase(name)) throw new DuplicateKeyException("NAME_TAKEN");

    var c = new PlayerCharacter();
    c.setCharacterId(UUID.randomUUID());
    c.setAccountId(accountId);
    c.setName(name);
    c.setLevel(1);
    c.setXp(0);
    c.setScene("World1");
    c.setPosX(20); c.setPosY(21.2f); c.setPosZ(20); //spawn locaiton (update this by race)
    c.setYawDegrees(0);
    c.setHpMult(BigDecimal.valueOf(1.0));
    c.setAtkMult(BigDecimal.valueOf(1.0));
    c.setDefMult(BigDecimal.valueOf(1.0));
    c.setHpCurrent(100);
    c.setCreatedUtc(OffsetDateTime.now());
    c.setUpdatedUtc(OffsetDateTime.now());
    chars.save(c);

    // Seed currency wallet rows (idempotent) so future wallet mutations always work.
    walletService.ensureWalletExists(c.getCharacterId());
    // inventoryService.ensureInventoryMeta(c.getCharacterId());

    return new CharacterSummaryDto(c.getCharacterId(), c.getName(), c.getLevel(), c.getXp(), c.getScene());
  }
}
