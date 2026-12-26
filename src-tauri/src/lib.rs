use serde_json::Value;
use std::fs;
use std::path::PathBuf;
use tauri::{AppHandle, Manager};

fn library_dir(app: &AppHandle) -> Result<PathBuf, String> {
    let dir = app
        .path()
        .app_data_dir()
        .map_err(|e| e.to_string())?
        .join("library");
    fs::create_dir_all(&dir).map_err(|e| e.to_string())?;
    Ok(dir)
}

fn check_id(id: &str) -> Result<(), String> {
    if id.is_empty()
        || id.len() > 128
        || !id.chars().all(|c| c.is_ascii_alphanumeric() || c == '-' || c == '_')
    {
        return Err("笔记编号无效".into());
    }
    Ok(())
}

fn note_file(app: &AppHandle, id: &str, ext: &str) -> Result<PathBuf, String> {
    check_id(id)?;
    Ok(library_dir(app)?.join(format!("note-{id}.{ext}")))
}

// 同目录写临时文件后一次替换，避免保存中断损坏笔记。
fn atomic_write(path: &PathBuf, bytes: &[u8]) -> Result<(), String> {
    let dir = path.parent().ok_or("路径无效")?;
    let temp = dir.join(format!(".tmp-{}-{}", std::process::id(), path.file_name().unwrap_or_default().to_string_lossy()));
    fs::write(&temp, bytes).map_err(|e| e.to_string())?;
    fs::rename(&temp, path).map_err(|e| {
        let _ = fs::remove_file(&temp);
        e.to_string()
    })
}

#[tauri::command]
async fn list_notes(app: AppHandle) -> Result<Vec<Value>, String> {
    let dir = library_dir(&app)?;
    let mut notes = Vec::new();
    for entry in fs::read_dir(&dir).map_err(|e| e.to_string())? {
        let entry = entry.map_err(|e| e.to_string())?;
        let name = entry.file_name().to_string_lossy().to_string();
        if !name.starts_with("note-") || !name.ends_with(".json") {
            continue;
        }
        let text = match fs::read_to_string(entry.path()) {
            Ok(t) => t,
            Err(_) => continue,
        };
        let mut value: Value = match serde_json::from_str(&text) {
            Ok(v) => v,
            Err(_) => continue,
        };
        if let Some(obj) = value.as_object_mut() {
            let pages = obj
                .remove("sheets")
                .and_then(|s| s.as_array().map(|a| a.len()))
                .unwrap_or(0);
            obj.insert("pages".into(), Value::from(pages));
        }
        notes.push(value);
    }
    notes.sort_by(|a, b| {
        b.get("updated").and_then(Value::as_i64).unwrap_or(0)
            .cmp(&a.get("updated").and_then(Value::as_i64).unwrap_or(0))
    });
    Ok(notes)
}

#[tauri::command]
async fn read_note(app: AppHandle, id: String) -> Result<String, String> {
    fs::read_to_string(note_file(&app, &id, "json")?).map_err(|e| e.to_string())
}

#[tauri::command]
async fn save_note(app: AppHandle, id: String, json: String) -> Result<(), String> {
    if json.is_empty() {
        return Err("笔记数据为空".into());
    }
    atomic_write(&note_file(&app, &id, "json")?, json.as_bytes())
}

#[tauri::command]
async fn delete_note(app: AppHandle, id: String) -> Result<(), String> {
    let _ = fs::remove_file(note_file(&app, &id, "pdf")?);
    fs::remove_file(note_file(&app, &id, "json")?).map_err(|e| e.to_string())
}

#[tauri::command]
async fn put_pdf(app: AppHandle, id: String, bytes: Vec<u8>) -> Result<(), String> {
    if bytes.is_empty() {
        return Err("PDF 内容为空".into());
    }
    atomic_write(&note_file(&app, &id, "pdf")?, &bytes)
}

#[tauri::command]
async fn get_pdf(app: AppHandle, id: String) -> Result<Vec<u8>, String> {
    fs::read(note_file(&app, &id, "pdf")?).map_err(|e| e.to_string())
}

#[tauri::command]
async fn export_file(name: String, bytes: Vec<u8>) -> Result<bool, String> {
    if bytes.is_empty() {
        return Err("导出内容为空".into());
    }
    let safe: String = name
        .chars()
        .map(|c| if "<>:\"/\\|?*".contains(c) || (c as u32) < 0x20 { '_' } else { c })
        .collect();
    let path = tauri::async_runtime::spawn_blocking(move || {
        rfd::FileDialog::new()
            .set_title("保存到本机")
            .set_file_name(&safe)
            .save_file()
    })
    .await
    .map_err(|e| e.to_string())?;
    match path {
        Some(path) => {
            atomic_write(&path, &bytes)?;
            Ok(true)
        }
        None => Ok(false),
    }
}

#[tauri::command]
fn toggle_fullscreen(window: tauri::Window) -> Result<bool, String> {
    let full = !window.is_fullscreen().map_err(|e| e.to_string())?;
    window.set_fullscreen(full).map_err(|e| e.to_string())?;
    Ok(full)
}

#[cfg_attr(mobile, tauri::mobile_entry_point)]
pub fn run() {
    tauri::Builder::default()
        .invoke_handler(tauri::generate_handler![
            list_notes,
            read_note,
            save_note,
            delete_note,
            put_pdf,
            get_pdf,
            export_file,
            toggle_fullscreen
        ])
        .run(tauri::generate_context!())
        .expect("知墨数学启动失败");
}
