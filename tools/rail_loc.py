# -*- coding: utf-8 -*-
"""折射轨道线 Boss 战新增 / 更新的状态文本（zhs / eng 同步写）。"""
import json
import os

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LOC = os.path.join(ROOT, "localization")

ZHS = {
    "DON_QUIXOTE_POWER_WHITE_MOON_KNIGHT.description":
        "最高1层。对不带有[gold]白月骑士-决斗对象[/gold]的对象造成的攻击伤害-100%。\n"
        "每受到300点生命损失（不含[red]流血[/red]）立刻结束玩家回合并直接行动，获得3点[gold]力量[/gold]。\n"
        "生命低于50%时锁血50%并转换阶段。\n"
        "受到的[red]流血[/red]伤害-75%，[red]流血[/red]最高叠加300级10层。\n"
        "免疫[gold]眩晕[/gold]。",
    "DON_QUIXOTE_POWER_WHITE_MOON_DUEL.description":
        "最大值为1。对施加者造成与受到的最终伤害+50%，对其他角色造成与受到的伤害固定为0（不受[gold]人工制品[/gold]影响）。\n"
        "对方回合结束时减一层。",
    "DON_QUIXOTE_POWER_ARROW_RED.title": "箭矢_红",
    "DON_QUIXOTE_POWER_ARROW_RED.description":
        "白月骑士的弹药。箭矢意图会随机消耗一支箭，把[gold]扎穿_箭矢_红[/gold]钉在被点名的玩家身上。",
    "DON_QUIXOTE_POWER_ARROW_WHITE.title": "箭矢_白",
    "DON_QUIXOTE_POWER_ARROW_WHITE.description":
        "白月骑士的弹药。箭矢意图会随机消耗一支箭，把[gold]扎穿_箭矢_白[/gold]钉在被点名的玩家身上。",
    "DON_QUIXOTE_POWER_ARROW_BLACK.title": "箭矢_黑",
    "DON_QUIXOTE_POWER_ARROW_BLACK.description":
        "白月骑士的弹药。箭矢意图会随机消耗一支箭，把[gold]扎穿_箭矢_黑[/gold]钉在被点名的玩家身上。",
    "DON_QUIXOTE_POWER_ARROW_BLUE.title": "箭矢_蓝",
    "DON_QUIXOTE_POWER_ARROW_BLUE.description":
        "白月骑士的弹药。箭矢意图会随机消耗一支箭，把[gold]扎穿_箭矢_蓝[/gold]钉在被点名的玩家身上。",
    "DON_QUIXOTE_POWER_IMPALED_RED.title": "扎穿_箭矢_红",
    "DON_QUIXOTE_POWER_IMPALED_RED.description":
        "每受到伤害时额外追加10点伤害，并获得1级1层[red]流血[/red]。\n"
        "拥有该状态的玩家死亡时，这支箭回到白月骑士身上。",
    "DON_QUIXOTE_POWER_IMPALED_WHITE.title": "扎穿_箭矢_白",
    "DON_QUIXOTE_POWER_IMPALED_WHITE.description":
        "每次受到超过20点生命损失时，获得20层[gold]精神裂痕[/gold]。\n"
        "拥有该状态的玩家死亡时，这支箭回到白月骑士身上。",
    "DON_QUIXOTE_POWER_IMPALED_BLACK.title": "扎穿_箭矢_黑",
    "DON_QUIXOTE_POWER_IMPALED_BLACK.description":
        "回合结束时随机消耗3张手牌，并获得10层[gold]精神裂痕[/gold]。\n"
        "拥有该状态的玩家死亡时，这支箭回到白月骑士身上。",
    "DON_QUIXOTE_POWER_IMPALED_BLUE.title": "扎穿_箭矢_蓝",
    "DON_QUIXOTE_POWER_IMPALED_BLUE.description":
        "每次受到生命损失时降低10点最大生命。\n"
        "拥有该状态的玩家死亡时，这支箭回到白月骑士身上。",
    "DON_QUIXOTE_POWER_EMOTION_LEVEL.title": "情感等级",
    "DON_QUIXOTE_POWER_EMOTION_LEVEL.description":
        "每累计造成或受到50点伤害提升1级，最高5级。\n"
        "每级使能量上限与回合开始的抽牌数+1，受到的伤害+10%。",
    "DON_QUIXOTE_POWER_MIND_SCAR.title": "精神裂痕",
    "DON_QUIXOTE_POWER_MIND_SCAR.description":
        "最高50层。\n"
        "10层：回合开始获得1层[gold]易损[/gold]。\n"
        "20层：回合开始获得1层[gold]虚弱[/gold]。\n"
        "30层：回合开始获得1层[gold]烟雾[/gold]。\n"
        "40层：回合开始失去5点[gold]临时力量[/gold]。\n"
        "50层：回合开始获得[gold]眩晕[/gold]，回合结束时清空精神裂痕并降低1级[gold]情感等级[/gold]。",
}

ENG = {
    "DON_QUIXOTE_POWER_WHITE_MOON_KNIGHT.description":
        "Max 1 stack. Deals 100% less attack damage to units without [gold]Knight of the White Moon - Duel Target[/gold].\n"
        "Every 300 HP lost (excluding [red]Bleed[/red]) immediately ends the players' turn and lets it act, gaining 3 [gold]Strength[/gold].\n"
        "Below 50% HP it locks at 50% and changes phase.\n"
        "Takes 75% less [red]Bleed[/red] damage; [red]Bleed[/red] caps at 300 strength and 10 stacks.\n"
        "Immune to [gold]Stun[/gold].",
    "DON_QUIXOTE_POWER_WHITE_MOON_DUEL.description":
        "Max 1. Deals and takes 50% more final damage with the applier; deals and takes 0 damage with everyone else (ignores [gold]Artifact[/gold]).\n"
        "Loses 1 stack at the end of the opponent's turn.",
    "DON_QUIXOTE_POWER_ARROW_RED.title": "Arrow (Red)",
    "DON_QUIXOTE_POWER_ARROW_RED.description":
        "Ammunition of the Knight of the White Moon. The Arrow intent spends a random arrow and pins [gold]Impaled Arrow (Red)[/gold] on the marked player.",
    "DON_QUIXOTE_POWER_ARROW_WHITE.title": "Arrow (White)",
    "DON_QUIXOTE_POWER_ARROW_WHITE.description":
        "Ammunition of the Knight of the White Moon. The Arrow intent spends a random arrow and pins [gold]Impaled Arrow (White)[/gold] on the marked player.",
    "DON_QUIXOTE_POWER_ARROW_BLACK.title": "Arrow (Black)",
    "DON_QUIXOTE_POWER_ARROW_BLACK.description":
        "Ammunition of the Knight of the White Moon. The Arrow intent spends a random arrow and pins [gold]Impaled Arrow (Black)[/gold] on the marked player.",
    "DON_QUIXOTE_POWER_ARROW_BLUE.title": "Arrow (Blue)",
    "DON_QUIXOTE_POWER_ARROW_BLUE.description":
        "Ammunition of the Knight of the White Moon. The Arrow intent spends a random arrow and pins [gold]Impaled Arrow (Blue)[/gold] on the marked player.",
    "DON_QUIXOTE_POWER_IMPALED_RED.title": "Impaled Arrow (Red)",
    "DON_QUIXOTE_POWER_IMPALED_RED.description":
        "Whenever this unit takes damage, it takes 10 more damage and gains 1 [red]Bleed[/red] strength and 1 stack.\n"
        "When this player dies, the arrow returns to the Knight of the White Moon.",
    "DON_QUIXOTE_POWER_IMPALED_WHITE.title": "Impaled Arrow (White)",
    "DON_QUIXOTE_POWER_IMPALED_WHITE.description":
        "Whenever this unit loses more than 20 HP at once, it gains 20 [gold]Mind Scar[/gold].\n"
        "When this player dies, the arrow returns to the Knight of the White Moon.",
    "DON_QUIXOTE_POWER_IMPALED_BLACK.title": "Impaled Arrow (Black)",
    "DON_QUIXOTE_POWER_IMPALED_BLACK.description":
        "At the end of its turn, randomly exhausts 3 cards from hand and gains 10 [gold]Mind Scar[/gold].\n"
        "When this player dies, the arrow returns to the Knight of the White Moon.",
    "DON_QUIXOTE_POWER_IMPALED_BLUE.title": "Impaled Arrow (Blue)",
    "DON_QUIXOTE_POWER_IMPALED_BLUE.description":
        "Whenever this unit loses HP, it loses 10 max HP.\n"
        "When this player dies, the arrow returns to the Knight of the White Moon.",
    "DON_QUIXOTE_POWER_EMOTION_LEVEL.title": "Emotion Level",
    "DON_QUIXOTE_POWER_EMOTION_LEVEL.description":
        "Every 50 damage dealt or taken raises this level by 1, up to 5.\n"
        "Each level gives +1 max energy, +1 card drawn at the start of the turn, and +10% damage taken.",
    "DON_QUIXOTE_POWER_MIND_SCAR.title": "Mind Scar",
    "DON_QUIXOTE_POWER_MIND_SCAR.description":
        "Max 50.\n"
        "10: gain 1 [gold]Vulnerable[/gold] at the start of the turn.\n"
        "20: gain 1 [gold]Weak[/gold].\n"
        "30: gain 1 [gold]Smog[/gold].\n"
        "40: lose 5 [gold]Temporary Strength[/gold].\n"
        "50: gain [gold]Stun[/gold]; at the end of the turn clear Mind Scar and lose 1 [gold]Emotion Level[/gold].",
}


def patch(rel, table):
    path = os.path.join(LOC, rel, "powers.json")
    with open(path, "r", encoding="utf-8") as handle:
        data = json.load(handle)

    added = 0
    for key, value in table.items():
        if key not in data:
            added += 1
        data[key] = value

    with open(path, "w", encoding="utf-8") as handle:
        json.dump(data, handle, ensure_ascii=False, indent=2)
        handle.write("\n")

    print(rel, "entries", len(data), "new", added)


patch("zhs", ZHS)
patch("eng", ENG)
