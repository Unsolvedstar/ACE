import { File, FileMode } from "expo-file-system";
import type { ImagePickerAsset } from "expo-image-picker";

// The server's limit of 10 MB is for the request as a whole, which is a little larger than the photo.
const MAX_PHOTO_BYTES = 10 * 1024 * 1024 - 4096;

// The formats that the server accepts, with the bytes that such a file starts with.
const FORMATS = [
  { type: "image/jpeg", extension: "jpg", start: [0xff, 0xd8, 0xff] },
  { type: "image/png", extension: "png", start: [0x89, 0x50, 0x4e, 0x47] },
];

// Looks at the file itself, because the picker describes the original: on Android it calls a photo
// image/heic or image/webp although it has already converted it to JPEG.
function readFormat(file: File) {
  const handle = file.open(FileMode.ReadOnly);
  try {
    const bytes = handle.readBytes(4);
    return FORMATS.find(({ start }) => start.every((byte, i) => bytes[i] === byte));
  } finally {
    handle.close();
  }
}

// Gets a photo that was just picked ready to be sent, or returns null if the server wouldn't accept it.
// An incident's photo has to be checked right away: later, when it is sent, there may be nobody left to
// choose another one. The prefix is for photos that come without a name.
export function toSendablePhoto(asset: ImagePickerAsset, prefix: string) {
  try {
    const file = new File(asset.uri);
    const format = readFormat(file);
    if (!format || file.size > MAX_PHOTO_BYTES) return null;
    const name = (asset.fileName ?? `${prefix}-${Date.now()}`).replace(/\.\w+$/, "").slice(0, 200);
    return { uri: asset.uri, name: `${name}.${format.extension}`, type: format.type };
  } catch {
    return null; // It can't even be read.
  }
}
