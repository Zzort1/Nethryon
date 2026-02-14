package au.com.riviana.rivianaserver.service;

import au.com.riviana.rivianaserver.api.txn.entities.ChatAuditEvent;
import au.com.riviana.rivianaserver.api.txn.repository.CharacterRepository;
import au.com.riviana.rivianaserver.api.txn.repository.ChatAuditRepository;
import au.com.riviana.rivianaserver.api.web.dtoModels.ChatAuditDto;
import lombok.RequiredArgsConstructor;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import java.time.Instant;
import java.time.OffsetDateTime;
import java.time.ZoneOffset;
import java.util.UUID;

@Service
@RequiredArgsConstructor
public class ChatAuditService {

  private final ChatAuditRepository repo;

  private final CharacterRepository characterRepo;

  @Transactional
  public void ingest(ChatAuditDto dto) {
    if (dto == null) throw new IllegalArgumentException("Body required");
    if (dto.accountId() == null) throw new IllegalArgumentException("accountId required");

    String msg = dto.message() != null ? dto.message().trim() : "";
    if (msg.isEmpty()) throw new IllegalArgumentException("message required");
    if (msg.length() > 512) throw new IllegalArgumentException("message max 512 chars");

    String channel = dto.channel() != null ? dto.channel().trim() : "";
    if (channel.isEmpty()) throw new IllegalArgumentException("channel required");
    if (channel.length() > 24) throw new IllegalArgumentException("channel max 24 chars");

    

    OffsetDateTime sentUtc = toUtc(dto.sentAtUnix());

    var e = new ChatAuditEvent();

    if ("whisper".equalsIgnoreCase(channel)) {
      if (dto.targetCharacterId() == null)
        throw new IllegalArgumentException("targetCharacterId required for whisper");

      UUID derivedTargetAcc = characterRepo.findAccountIdByCharacterId(dto.targetCharacterId());
      if (derivedTargetAcc == null)
        throw new IllegalArgumentException("targetCharacterId not found");

      e.setTargetCharacterId(dto.targetCharacterId());
      e.setTargetAccountId(derivedTargetAcc);

      // keep the provided name as a convenience, but cap length
      e.setTargetCharacterName(safe(dto.targetCharacterName(), 40));
    } else {
      // non-whisper channels should generally have no target info
      e.setTargetCharacterId(null);
      e.setTargetAccountId(null);
      e.setTargetCharacterName(null);
    }

    e.setAccountId(dto.accountId());
    e.setCharacterId(dto.characterId());
    e.setCharacterName(safe(dto.characterName(), 40));
    e.setChannel(channel);
    e.setScene(safe(dto.scene(), 100));
    e.setMessage(msg);
    e.setSentUtc(sentUtc);

    repo.save(e);
  }

  private static String safe(String s, int max) {
    if (s == null) return null;
    s = s.trim();
    if (s.isEmpty()) return null;
    return s.length() <= max ? s : s.substring(0, max);
  }

  private static OffsetDateTime toUtc(long sentAtUnix) {
    // Heuristic: seconds vs milliseconds
    Instant instant = sentAtUnix > 1_000_000_000_000L
        ? Instant.ofEpochMilli(sentAtUnix)
        : Instant.ofEpochSecond(sentAtUnix);

    return OffsetDateTime.ofInstant(instant, ZoneOffset.UTC);
  }
}
