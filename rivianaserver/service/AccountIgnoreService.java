package au.com.riviana.rivianaserver.service;

import java.time.OffsetDateTime;
import java.util.UUID;

import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;
import org.springframework.web.server.ResponseStatusException;
import org.springframework.http.HttpStatus;

import au.com.riviana.rivianaserver.api.txn.entities.AccountIgnore;
import au.com.riviana.rivianaserver.api.txn.entities.AccountIgnoreId;
import au.com.riviana.rivianaserver.api.txn.repository.AccountIgnoreRepository;
import au.com.riviana.rivianaserver.api.txn.repository.CharacterRepository;
import au.com.riviana.rivianaserver.api.web.dtoModels.IgnoredCharactersResponse;
import lombok.RequiredArgsConstructor;

@Service
@RequiredArgsConstructor
public class AccountIgnoreService {
  private final AccountIgnoreRepository accountIgnores;
  private final CharacterRepository characters;

  @Transactional
  public void ignoreCharacter(UUID accountId, String targetCharacterName) {
    var targetCharacter = characters.findByNameIgnoreCase(targetCharacterName.trim())
        .orElseThrow(() -> new ResponseStatusException(HttpStatus.NOT_FOUND, "target character not found"));

    if (accountId.equals(targetCharacter.getAccountId())) {
      throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "Cannot ignore your own account");
    }

    var id = new AccountIgnoreId(accountId, targetCharacter.getAccountId());
    var ignore = new AccountIgnore();
    ignore.setId(id);
    ignore.setSourceCharacterId(targetCharacter.getCharacterId());
    ignore.setCreatedUtc(OffsetDateTime.now());

    accountIgnores.save(ignore);
  }

  @Transactional
  public void unignoreCharacter(UUID accountId, String targetCharacterName) {
    var targetCharacter = characters.findByNameIgnoreCase(targetCharacterName.trim())
        .orElseThrow(() -> new ResponseStatusException(HttpStatus.NOT_FOUND, "target character not found"));

    if (accountId.equals(targetCharacter.getAccountId())) {
      throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "Cannot unignore your own account");
    }

    var id = new AccountIgnoreId(accountId, targetCharacter.getAccountId());
    var existingIgnore = accountIgnores.findById(id)
        .orElseThrow(() -> new ResponseStatusException(HttpStatus.NOT_FOUND, "ignore entry not found"));

    accountIgnores.delete(existingIgnore);
  }

  @Transactional(readOnly = true)
  public IgnoredCharactersResponse list(UUID accountId) {
    var sources = accountIgnores.findSourceIgnores(accountId);
    var ignoredCharacterIds = accountIgnores.findIgnoredCharacterIds(accountId);
    return new IgnoredCharactersResponse(sources, ignoredCharacterIds);
  }
}
