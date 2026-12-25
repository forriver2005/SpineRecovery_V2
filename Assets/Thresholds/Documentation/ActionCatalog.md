# 已交付的动作键

程序从 JSON 自动读取当前可用键。此表便于开发人员查询，不参与注册。以下十项都支持 `simple`、`standard`、`hard`。

| 动作 | actionKey | 测量部位 part | 说明 |
|---|---|---|---|
| 鸟狗 | bird_dog | LeftHand、RightHand、LeftUpperLeg、RightUpperLeg | 对侧手腿，腿部取膝至踝的 70% |
| 死虫 | dead_bug | LeftHand、RightHand、LeftUpperLeg、RightUpperLeg | 对侧手腿，腿部取膝至踝的 70% |
| 卧位猫 | cat_camel | Chest | 胸部相对骨盆 |
| 卷腹 | curl_up | Chest | 胸部相对骨盆 |
| 臀桥 | hip_thrust | Hips | 骨盆相对胸部 |
| 侧桥 | side_bridge | Hips | 骨盆相对胸部，右支撑使用侧向反射 |
| 放松脊柱 | spine_relax | RightLowerLeg、LeftLowerLeg | 两膝分别计算 |
| 鸟狗只动手 | bird_dog_arms_only | LeftHand、RightHand | 腕相对骨盆 |
| 鸟狗只动腿 | bird_dog_legs_only | RightLowerLeg、LeftLowerLeg | 膝相对骨盆 |
| 死虫只动腿 | dead_bug_legs_only | RightLowerLeg、LeftLowerLeg | 膝相对骨盆 |

动作标识与显示名称相互独立。更改中文名称无需改变动作键。业务端自行定义左右次序、同时到位、回位和支撑规则。
