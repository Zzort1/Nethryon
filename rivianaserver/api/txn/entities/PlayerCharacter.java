package au.com.riviana.rivianaserver.api.txn.entities;

import java.time.OffsetDateTime;
import java.util.UUID;

import org.hibernate.annotations.JdbcTypeCode;
import org.hibernate.type.SqlTypes;

import jakarta.persistence.*;
import lombok.Data;

@Data
@Entity
@Table(name = "characters", catalog = "game_txn") 
public class PlayerCharacter {

    @Id
    @Column(name = "character_id", columnDefinition = "CHAR(36)")
    @JdbcTypeCode(SqlTypes.VARCHAR)
    private UUID characterId;

    @Version
    private Long version;

    @JdbcTypeCode(SqlTypes.CHAR)
    @Column(name = "account_id", length = 36, nullable = false)
    private UUID accountId;

    @Column(name = "name", unique = true)
    private String name;
    @Column(name = "level")
    private int level;
    @Column(name = "xp")
    private int xp;

    /**
     * Server-side progress flush idempotency.
     * Unity dedicated server sends periodic /progress/flush snapshots with a sessionId + monotonic sequence.
     * We persist the last applied pair to safely ignore duplicates/retries.
     */
    @Column(name = "progress_session_id", length = 64)
    private String progressSessionId;

    @Column(name = "progress_sequence")
    private long progressSequence;

    @Column(name = "scene")
    private String scene = "Main";
    @Column(name = "pos_x")
    private float posX;
    @Column(name = "pos_y")
    private float posY;
    @Column(name = "pos_z")
    private float posZ;
    @Column(name = "yaw_degrees")
    private float yawDegrees;

    @Column(name = "hp_mult")
    private java.math.BigDecimal hpMult;
    @Column(name = "atk_mult")
    private java.math.BigDecimal atkMult;
    @Column(name = "def_mult")
    private java.math.BigDecimal defMult;
    @Column(name = "hp_current")
    private int hpCurrent;

    @Column(name="created_utc") private OffsetDateTime createdUtc;
    @Column(name="updated_utc") private OffsetDateTime updatedUtc;

    @Column(name="corpse_scene")
    private String corpseScene;

    @Column(name="corpse_pos_x")
    private Float corpsePosX;
    @Column(name="corpse_pos_y")
    private Float corpsePosY;
    @Column(name="corpse_pos_z")
    private Float corpsePosZ;

    @Column(name="corpse_rot_x")
    private Float corpseRotX;
    @Column(name="corpse_rot_y")
    private Float corpseRotY;
    @Column(name="corpse_rot_z")
    private Float corpseRotZ;
    @Column(name="corpse_rot_w")
    private Float corpseRotW;

    @Column(name="corpse_pose_norm")
    private Float corpsePoseNorm;

}
