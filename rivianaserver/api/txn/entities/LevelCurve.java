package au.com.riviana.rivianaserver.api.txn.entities;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import lombok.Data;

@Data
@Entity
@Table(name = "level_curve", catalog = "game_ref") // MySQL -> use catalog
public class LevelCurve {
    @Id
    private Integer level;
    @Column(name = "base_hp")
    private Integer baseHp;
    @Column(name = "base_atk")
    private Integer baseAtk;
    @Column(name = "base_def")
    private Integer baseDef;
    @Column(name = "xp_to_next")
    private Integer xpToNext;
}
