"""Local document worker. A single JSON request is read from stdin."""
import json
import os
import shutil
from pathlib import Path
import sys
import tempfile

import pymupdf as pdf


def open_document(path):
    doc = pdf.open(path)
    if doc.needs_pass:
        doc.close()
        raise ValueError(f"Unlock {path.name} before processing it.")
    if doc.is_pdf:
        return doc
    try:
        return pdf.open("pdf", doc.convert_to_pdf())
    finally:
        doc.close()



def save_adjacent(source, label, suffix, write, smaller=False):
    fd, name = tempfile.mkstemp(prefix=".cai-", suffix=suffix, dir=source.parent)
    os.close(fd)
    temp = Path(name)
    try:
        write(temp)
        if smaller and temp.stat().st_size >= source.stat().st_size:
            return None
        for number in range(1, 10000):
            ordinal = f" ({number})" if number > 1 else ""
            dest = source.with_name(f"{source.stem} - {label}{ordinal}{suffix}")
            try:
                # Link publishes the complete output atomically without overwriting any file.
                os.link(temp, dest)
                return dest
            except FileExistsError:
                continue
            except OSError:
                if os.name != "nt":
                    raise
                # On Windows rename is non-overwriting, including on volumes without hard links.
                try:
                    os.rename(temp, dest)
                    return dest
                except FileExistsError:
                    continue
        raise ValueError("No available output filename.")
    finally:
        temp.unlink(missing_ok=True)


def batch_result(paths, results):
    saved = [str(item) for item in results if item is not None]
    messages = [
        f"Saved {result.name} · {result.stat().st_size:,} bytes"
        if result is not None else f"{source.name} is already smaller than the optimized version."
        for source, result in zip(paths, results)
    ]
    return {"text": "\n".join(messages), "paths": saved}


def compress_image(source):
    from PIL import Image, ImageOps

    with Image.open(source) as original:
        if getattr(original, "n_frames", 1) != 1:
            raise ValueError(f"{source.name} contains multiple frames. Choose a single-frame image.")
        image = ImageOps.exif_transpose(original)
        image.thumbnail((2400, 2400), Image.Resampling.LANCZOS)
        options = {"icc_profile": original.info["icc_profile"]} if original.info.get("icc_profile") else {}
        if original.format == "JPEG":
            if image.mode not in ("RGB", "L", "CMYK"):
                image = image.convert("RGB")
            options.update(quality=76, optimize=True, progressive=True)
            codec, suffix = "JPEG", source.suffix.lower()
        elif original.format == "WEBP":
            options.update(quality=76, method=4)
            codec, suffix = "WEBP", ".webp"
        else:
            options.update(optimize=True)
            if image.mode == "CMYK":
                image = image.convert("RGB")
                options.pop("icc_profile", None)
            codec, suffix = "PNG", ".png"
        return save_adjacent(source, "compressed", suffix,
                             lambda temp: image.save(temp, format=codec, **options), smaller=True)



def targeted_image(source, export, target):
    from PIL import Image, ImageOps

    with Image.open(source) as original:
        if getattr(original, "n_frames", 1) != 1:
            raise ValueError("Choose a single-frame image.")
        codec = original.format if original.format in ("JPEG", "WEBP") else "PNG"
        suffix = {"JPEG": ".jpg", "WEBP": ".webp", "PNG": ".png"}[codec]
        prepared = ImageOps.exif_transpose(original)
        has_alpha = "A" in prepared.getbands() or "transparency" in prepared.info
        mode = "RGBA" if has_alpha and codec != "JPEG" else "RGB"
        if prepared.mode not in ("RGB", "RGBA", "L", "LA", "P") or codec == "JPEG" and prepared.mode not in ("RGB", "L"):
            prepared = prepared.convert(mode)
        if prepared.mode == "P" and codec == "WEBP":
            prepared = prepared.convert(mode)
        best = export / (source.stem + " - compressed" + suffix)
        attempt = export / ("candidate" + suffix)
        longest = max(prepared.size)
        for index, quality in enumerate((88, 79, 68, 57, 45, 34, 25, 18, 13)):
            scale = 1 if index == 0 else .75 ** (index - 1)
            extent = max(1, round(longest * scale))
            sample = prepared.copy()
            try:
                sample.thumbnail((extent, extent), Image.Resampling.LANCZOS)
                options = {"quality": quality, "optimize": True} if codec != "PNG" else {"optimize": True}
                sample.save(attempt, format=codec, **options)
            finally:
                sample.close()
            if not best.exists() or attempt.stat().st_size < best.stat().st_size:
                attempt.replace(best)
            if best.stat().st_size <= target:
                break
        attempt.unlink(missing_ok=True)
        return best


def targeted_pdf(source, export, target):
    best = export / (source.stem + " - compressed.pdf")
    attempt = export / "candidate.pdf"
    for settings in (None, (180, 82), (125, 70), (92, 56), (64, 43), (42, 30), (30, 20)):
        with open_document(source) as document:
            if settings is not None:
                dpi, quality = settings
                # Each trial starts from the original, keeping its text and pages.
                if not any(page.get_images() for page in document):
                    break
                document.rewrite_images(dpi_threshold=dpi + 1, dpi_target=dpi, quality=quality)
            document.save(attempt, garbage=4, deflate=True, use_objstms=1)
        if not best.exists() or attempt.stat().st_size < best.stat().st_size:
            attempt.replace(best)
        if best.stat().st_size <= target:
            break
    attempt.unlink(missing_ok=True)
    return best


def compress_to_target(paths, target, export_root):
    if type(target) is not int or target < 1:
        raise ValueError("Choose a positive target size.")
    root = Path(export_root).resolve(strict=True)
    results, failures = [], []
    for index, source in enumerate(paths):
        export = root / str(index + 1)
        export.mkdir()
        try:
            original_bytes = source.stat().st_size
            if original_bytes <= target:
                dest = export / (source.stem + " - copy" + source.suffix)
                shutil.copyfile(source, dest)
            else:
                worker = targeted_pdf if source.suffix.lower() == ".pdf" else targeted_image
                dest = worker(source, export, target)
                if dest.stat().st_size >= original_bytes:
                    dest.unlink()
                    dest = export / (source.stem + " - copy" + source.suffix)
                    shutil.copyfile(source, dest)
            size = dest.stat().st_size
            results.append({"name": dest.name, "path": str(dest), "size_bytes": size,
                            "met_target": size <= target, "original_bytes": original_bytes})
        except Exception as exc:
            for artifact in export.iterdir():
                artifact.unlink()
            export.rmdir()
            failures.append({"name": source.name, "error": str(exc)})
    return {"exports": results, "failures": failures}

def merge_word(paths):
    from docx import Document
    try:
        from docxcompose.composer import Composer
    except ImportError:
        raise ValueError("Install the local document tools with: python -m pip install docxcompose") from None
    if len(paths) < 2 or any(path.suffix.lower() != ".docx" for path in paths):
        raise ValueError("Choose two or more Word (.docx) files in order.")
    merged = Composer(Document(paths[0]))
    for path in paths[1:]:
        merged.append(Document(path))
    dest = save_adjacent(paths[0], "merged", ".docx", lambda temp: merged.save(str(temp)))
    return {"text": f"Saved {dest.name} · {dest.stat().st_size:,} bytes", "path": str(dest)}


def edit_pdf(source, rotate=False):
    with open_document(source) as document:
        if rotate:
            for page in document:
                page.set_rotation((page.rotation + 90) % 360)
        else:
            document.rewrite_images(dpi_threshold=180, dpi_target=144, quality=76)
        return save_adjacent(source, "rotated" if rotate else "compressed", ".pdf",
                             lambda temp: document.save(temp, garbage=4, deflate=True, use_objstms=1),
                             smaller=not rotate)


def replace_word(source, find, replacement):
    from docx import Document
    from docx.oxml.ns import qn

    document = Document(source)
    count = 0
    text_elements = {qn("w:rPr"), qn("w:t")}

    def replace_in(container):
        nonlocal count
        for paragraph in container.paragraphs:
            for run in paragraph.runs:
                if find in run.text and all(element.tag in text_elements for element in run._element):
                    count += run.text.count(find)
                    run.text = run.text.replace(find, replacement)
        for table in container.tables:
            cells = set()
            for row in table.rows:
                for cell in row.cells:
                    if cell._tc not in cells:
                        cells.add(cell._tc)
                        replace_in(cell)

    replace_in(document)
    if not count:
        return None, f"{source.name} has no matching text in its body or tables."
    dest = save_adjacent(source, "edited", ".docx", lambda temp: document.save(str(temp)))
    return str(dest), f"Saved {dest.name} · {count} replacement{'s' if count != 1 else ''}"

def process(request):
    action = request["action"]
    if action == "compress_target":
        return compress_to_target([Path(item) for item in request["files"]], request["target_bytes"], request["export_folder"])
    paths = [Path(item).resolve(strict=True) for item in request["files"]]
    if action == "merge_word":
        return merge_word(paths)
    if action == "replace_word":
        find, replacement = request.get("find"), request.get("replacement")
        if not find or not isinstance(replacement, str) or any(path.suffix.lower() != ".docx" for path in paths):
            raise ValueError("Choose Word files and enter text to find and replace.")
        results = [replace_word(path, find, replacement) for path in paths]
        return {"text": "\n".join(message for _, message in results),
                "paths": [path for path, _ in results if path is not None]}
    if action == "compress_images":
        return batch_result(paths, [compress_image(path) for path in paths])
    if action in ("compress_pdfs", "rotate_pdf"):
        if not paths or any(path.suffix.lower() != ".pdf" for path in paths):
            raise ValueError("Choose one or more PDFs.")
        return batch_result(paths, [edit_pdf(path, rotate=action == "rotate_pdf") for path in paths])
    if action in ("word", "document"):
        import html
        from docx import Document
        from docx.shared import Inches
        word = Document() if action == "word" else None
        root = Path.home() / "Documents"
        root.mkdir(exist_ok=True)
        import uuid
        dest = root / ("CAI document " + uuid.uuid4().hex[:8] + (".docx" if word is not None else ".pdf"))
        with pdf.open() as output:
            for path in paths:
                if path.suffix.lower() in (".md", ".txt", ".csv"):
                    text = path.read_text(encoding="utf-8-sig")
                    if word is not None:
                        word.add_paragraph(text)
                    else:
                        story = pdf.Story(html="<pre style='white-space:pre-wrap'>" + html.escape(text) + "</pre>")
                        import io
                        buf = io.BytesIO()
                        writer = pdf.DocumentWriter(buf)
                        more = True
                        while more:
                            device = writer.begin_page(pdf.paper_rect("a4"))
                            more, _ = story.place(pdf.Rect(40,40,555,800))
                            story.draw(device)
                            writer.end_page()
                        writer.close()
                        with pdf.open("pdf",buf.getvalue()) as part:
                            output.insert_pdf(part)
                elif word is not None:
                    word.add_picture(str(path), width=Inches(6))
                else:
                    with open_document(path) as part:
                        output.insert_pdf(part)
            if word is not None:
                word.save(dest)
            else:
                output.save(dest)
        return {"text": "Saved " + dest.name, "path": str(dest)}
    if action == "inspect":
        results = []
        for path in paths:
            if path.suffix.lower() in (".txt", ".md", ".csv", ".log", ".json", ".py", ".js", ".jsx", ".ts", ".tsx", ".cs", ".cpp", ".c", ".java", ".html", ".css", ".rs"):
                with path.open(encoding="utf-8-sig", errors="replace") as stream:
                    sample = stream.read(6000)
                results.append(f"{path.name}\n{sample}")
            elif path.suffix.lower() == ".docx":
                from docx import Document
                document = Document(path)
                results.append(path.name + "\n" + "\n".join(p.text for p in document.paragraphs)[:6000])
            elif path.suffix.lower() == ".pdf":
                with open_document(path) as doc:
                    sample = " ".join(doc[i].get_text()[:2500] for i in range(min(len(doc), 4)))[:6000]
                    results.append(f"{path.name} · {len(doc)} pages\n{sample.strip() or 'No selectable text.'}")
            else:
                results.append(f"{path.name} · {path.suffix or 'file'} · {path.stat().st_size:,} bytes")
        return {"text": "\n\n".join(results)[:24000]}
    if action not in ("merge", "compress", "convert", "compact"):
        raise ValueError("Unknown PDF operation.")
    if action == "compress" and (len(paths) != 1 or paths[0].suffix.lower() != ".pdf"):
        raise ValueError("Attach one PDF to compress.")
    if action == "merge" and len(paths) < 2:
        raise ValueError("Attach at least two PDFs or images in page order.")
    source = paths[0]
    if action == "merge" and request.get("export_folder"):
        source = Path(request["export_folder"]).resolve(strict=True) / source.name
    if action == "compress":
        dest = edit_pdf(source)
        if dest is None:
            return {"text": "This PDF is already smaller than the optimized version. Kept the original."}
    else:
        label = {"merge": "merged", "convert": "converted", "compact": "compressed"}[action]

        def write(temp):
            with pdf.open() as result:
                for path in paths:
                    with open_document(path) as pages:
                        result.insert_pdf(pages)
                if action == "compact":
                    result.rewrite_images(dpi_threshold=150, dpi_target=120, quality=70)
                result.save(temp, garbage=4, deflate=True, use_objstms=1)

        dest = save_adjacent(source, label, ".pdf", write)
    return {"path": str(dest), "text": f"Saved {dest.name} · {dest.stat().st_size:,} bytes"}


if __name__ == "__main__":
    sys.stdin.reconfigure(encoding="utf-8-sig")
    sys.stdout.reconfigure(encoding="utf-8")
    try:
        print(json.dumps(process(json.load(sys.stdin))))
    except Exception as exc:
        print(json.dumps({"error": str(exc)}))
        sys.exit(1)
