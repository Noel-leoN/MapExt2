import React from "react";
import { useValue } from "cs2/api";
import { radio } from "cs2/bindings";
import { ModuleRegistryExtend } from "cs2/modding";
import { SIMPLE_RADIO_NETWORK } from "../bindings";
import { SimpleRadioPlaylist } from "./SimpleRadioPlaylist";

/**
 * 原版电台面板 StationDetail 扩展包装器。
 *
 * 外层严格只无条件调用 useValue(radio.selectedNetwork$)，避免切台时 Hook 数量变化
 * 触发 React Error #310；歌单的所有绑定与状态全部下沉到独立子组件 SimpleRadioPlaylist，
 * 切回原版电台时 songs$ 订阅自动归零、C# 侧零跨桥序列化。
 */
export const PlaylistDetailWrapper: ModuleRegistryExtend = (Component) => {
    return (props: any) => {
        const selectedNetwork = useValue(radio.selectedNetwork$);
        if (selectedNetwork === SIMPLE_RADIO_NETWORK) {
            return <SimpleRadioPlaylist className={props?.className} />;
        }
        return <Component {...props} />;
    };
};
