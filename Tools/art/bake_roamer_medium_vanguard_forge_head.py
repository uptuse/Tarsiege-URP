#!/usr/bin/env python3
"""Translate the selected Offset Crest head treatment into Forge's palette."""

import os

import numpy as np
from PIL import Image


REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
APPROVED = os.path.join(
    REPO, "Assets/Resources/Textures/Character/RoamerMediumApproved")
DECALS = os.path.join(
    REPO, "Assets/Textures/Character/Review/RoamerMediumHeadDecals")
OUTPUT = os.path.join(
    REPO, "Assets/Textures/Character/Review/RoamerMediumVanguard")


def unit_chroma(color):
    color = color.astype(np.float32)
    return color / np.maximum(color.sum(axis=-1, keepdims=True), 1.0)


def main():
    os.makedirs(OUTPUT, exist_ok=True)
    forge = np.asarray(Image.open(os.path.join(
        APPROVED, "T_Roamer_Medium_Head_Forge_BaseColor.png")).convert("RGBA"),
        dtype=np.float32)
    gale_decal = np.asarray(Image.open(os.path.join(
        DECALS, "T_Roamer_Medium_Head_Decal_OffsetCrest_BaseColor.png")).convert(
            "RGBA"), dtype=np.float32)
    mask_image = Image.open(os.path.join(
        DECALS, "T_Roamer_Medium_Head_Decal_OffsetCrest_Mask.png")).convert("L")
    if mask_image.size != (forge.shape[1], forge.shape[0]):
        mask_image = mask_image.resize(
            (forge.shape[1], forge.shape[0]), Image.Resampling.LANCZOS)
    mask = np.asarray(mask_image, dtype=np.float32) / 255.0

    source = gale_decal[..., :3]
    source_chroma = unit_chroma(source)
    navy = unit_chroma(np.asarray((15, 30, 50), dtype=np.float32))
    moss = unit_chroma(np.asarray((44, 61, 34), dtype=np.float32))
    navy_distance = np.linalg.norm(source_chroma - navy, axis=-1)
    moss_distance = np.linalg.norm(source_chroma - moss, axis=-1)
    accent_region = moss_distance < navy_distance

    source_luma = (source[..., 0] * .2126 + source[..., 1] * .7152 +
                   source[..., 2] * .0722)
    navy_luma = 15 * .2126 + 30 * .7152 + 50 * .0722
    moss_luma = 44 * .2126 + 61 * .7152 + 34 * .0722
    reference = np.where(accent_region, moss_luma, navy_luma)
    detail = np.clip(source_luma / np.maximum(reference, 1.0), .76, 1.12)

    forge_graphite = np.asarray((29, 31, 34), dtype=np.float32)
    forge_orange = np.asarray((148, 57, 15), dtype=np.float32)
    translated = np.where(
        accent_region[..., None], forge_orange, forge_graphite) * detail[..., None]
    translated = np.clip(translated, 0, 255)

    result = forge.copy()
    blend = np.clip(mask[..., None], 0.0, 1.0)
    result[..., :3] = result[..., :3] * (1.0 - blend) + translated * blend
    output_path = os.path.join(
        OUTPUT, "T_Roamer_Medium_Head_Forge_OffsetCrest_BaseColor.png")
    Image.fromarray(np.uint8(np.clip(result, 0, 255)), "RGBA").save(output_path)
    print(output_path)


if __name__ == "__main__":
    main()
