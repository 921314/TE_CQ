using System.ComponentModel;

namespace EGamePlay.Combat
{
    [Description("属性类型")]
    //[LabelWidth(50)]
    public enum AttributeType
    {
        [Description("（空）")]
        None = 0,

        [Description("生命值上限")]
        HealthPointMax = 999,
        [Description("生命值")]
        HealthPoint = 1000,
        [Description("攻击力")]
        Attack = 1001,
        [Description("护甲值")]
        Defense = 1002,
        [Description("法术强度")]
        AbilityPower = 1003,
        [Description("魔法抗性")]
        SpellResistance = 1004,
        [Description("吸血")]
        SuckBlood = 1005,

        [Description("暴击概率")]
        CriticalProbability = 2001,
        [Description("移动速度")]
        MoveSpeed = 2002,
        [Description("攻击速度")]
        AttackSpeed = 2003,

        [Description("护盾值")]
        ShieldValue = 3001,

        [Description("造成伤害")]
        CauseDamage = 4001,
    }
}
