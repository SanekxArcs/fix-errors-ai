package com.sanekxarcs.fixerrors.ui

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.material.icons.filled.KeyboardArrowUp
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import com.sanekxarcs.fixerrors.core.ActionDef
import com.sanekxarcs.fixerrors.core.Actions
import com.sanekxarcs.fixerrors.data.Store

private fun isEdited(action: ActionDef): Boolean {
    val original = Actions.default(action.id) ?: return false
    return action.label.trim() != original.label || action.prompt.trim() != original.prompt.trim()
}

private fun newId(): String = "custom_${System.currentTimeMillis()}"

/**
 * The list of actions in the menus. Each one is a name and the instruction sent
 * to the AI; any of them can be renamed, rewritten, moved or deleted, and new
 * ones added.
 */
@Composable
fun PromptsTab() {
    var actions by remember { mutableStateOf(Store.actions) }
    fun save(list: List<ActionDef>) {
        actions = list
        Store.actions = list
    }

    var adding by remember { mutableStateOf<String?>(null) }
    var deleting by remember { mutableStateOf<ActionDef?>(null) }
    var restoring by remember { mutableStateOf(false) }

    Column(
        Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState())
            .padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Text("Prompts", style = MaterialTheme.typography.headlineSmall)
        SectionHeader("Words to keep", "Names, brands and terms the AI must not change. They are added to every prompt and to voice input.")
        SectionCard {
            var words by remember { mutableStateOf(Store.settings.keepWords) }
            OutlinedTextField(
                value = words,
                onValueChange = {
                    words = it
                    Store.settings = Store.settings.copy(keepWords = it)
                },
                placeholder = { Text("One per line, for example:\nGitHub\nŁódź") },
                minLines = 2,
                maxLines = 8,
                modifier = Modifier.fillMaxWidth(),
            )
        }
        SectionHeader(
            "Your actions",
            "Everything in the action menu. Rename, rewrite, reorder or delete any of them, or add your own. Changes save automatically.",
        )
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Button(onClick = { adding = "prompt" }) { Text("Add a prompt") }
            OutlinedButton(onClick = { adding = "translation" }) { Text("Add a translation") }
        }

        actions.forEachIndexed { index, action ->
            key(action.id) {
                SectionCard {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        OutlinedTextField(
                            value = action.label,
                            onValueChange = { name -> save(actions.map { if (it.id == action.id) it.copy(label = name) else it }) },
                            label = { Text("Name") },
                            singleLine = true,
                            modifier = Modifier.weight(1f),
                        )
                        IconButton(enabled = index > 0, onClick = {
                            save(actions.toMutableList().apply { add(index - 1, removeAt(index)) })
                        }) { Icon(Icons.Default.KeyboardArrowUp, contentDescription = "Move up") }
                        IconButton(enabled = index < actions.size - 1, onClick = {
                            save(actions.toMutableList().apply { add(index + 1, removeAt(index)) })
                        }) { Icon(Icons.Default.KeyboardArrowDown, contentDescription = "Move down") }
                        IconButton(onClick = { deleting = action }) {
                            Icon(Icons.Default.Delete, contentDescription = "Delete", tint = MaterialTheme.colorScheme.error)
                        }
                    }
                    if (Actions.hasPrompt(action.id)) {
                        OutlinedTextField(
                            value = action.prompt,
                            onValueChange = { prompt -> save(actions.map { if (it.id == action.id) it.copy(prompt = prompt) else it }) },
                            label = { Text("Prompt") },
                            placeholder = { Text("What should the AI do with the text?") },
                            minLines = 2,
                            maxLines = 12,
                            textStyle = MaterialTheme.typography.bodyMedium,
                            modifier = Modifier.fillMaxWidth(),
                        )
                    } else {
                        Muted(Actions.NO_PROMPT_NOTES.getValue(action.id))
                    }
                    if (action.id == Actions.FIX_GRAMMAR) Muted("Also what a tap on the floating button does.")
                    if (!Actions.isBuiltIn(action.id)) {
                        Row { Tag("Yours", MaterialTheme.colorScheme.primary) }
                    } else if (isEdited(action)) {
                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            Tag("Edited", MaterialTheme.colorScheme.primary)
                            TextButton(onClick = {
                                val original = Actions.default(action.id)!!
                                save(actions.map { if (it.id == action.id) original else it })
                            }) { Text("Reset") }
                        }
                    }
                }
            }
        }

        if (actions.isEmpty()) {
            EmptyState("No actions", "Add a prompt above, or restore the default ones below.")
        }

        Row(verticalAlignment = Alignment.CenterVertically) {
            val missing = Actions.DEFAULTS.count { original -> actions.none { it.id == original.id } }
            Muted(
                "${actions.size} action${if (actions.size == 1) "" else "s"}" +
                    if (missing > 0) " · $missing default one${if (missing == 1) "" else "s"} deleted" else "",
                Modifier.weight(1f),
            )
            OutlinedButton(
                enabled = missing > 0 || actions.any(::isEdited),
                onClick = { restoring = true },
            ) { Text("Restore defaults") }
        }
    }

    when (adding) {
        "prompt" -> AddDialog(
            title = "Add a prompt",
            nameLabel = "Name",
            namePlaceholder = "e.g. Explain like I'm five",
            withPrompt = true,
            onDismiss = { adding = null },
            onAdd = { name, prompt ->
                save(actions + ActionDef(newId(), name, prompt))
                adding = null
            },
        )
        "translation" -> AddDialog(
            title = "Add a translation",
            nameLabel = "Language",
            namePlaceholder = "e.g. German, Spanish (Mexico)",
            withPrompt = false,
            onDismiss = { adding = null },
            onAdd = { language, _ ->
                // Next to the other translations when there are any.
                val after = actions.indexOfLast { it.label.startsWith("Translate") }
                val added = ActionDef(newId(), "Translate → $language", Actions.translatePrompt(language))
                save(actions.toMutableList().apply { add(if (after >= 0) after + 1 else size, added) })
                adding = null
            },
        )
    }

    deleting?.let { action ->
        AlertDialog(
            onDismissRequest = { deleting = null },
            title = { Text("Delete “${action.label.ifBlank { "Untitled action" }}”?") },
            text = {
                Text(
                    if (Actions.isBuiltIn(action.id)) "It leaves the menus. “Restore defaults” brings it back."
                    else "It leaves the menus and its prompt is deleted for good."
                )
            },
            confirmButton = {
                TextButton(onClick = {
                    save(actions.filter { it.id != action.id })
                    deleting = null
                }) { Text("Delete", color = MaterialTheme.colorScheme.error) }
            },
            dismissButton = { TextButton(onClick = { deleting = null }) { Text("Cancel") } },
        )
    }

    if (restoring) {
        AlertDialog(
            onDismissRequest = { restoring = false },
            title = { Text("Restore the default actions?") },
            text = { Text("Deleted default actions come back and edited ones return to their original name and prompt. The actions you added stay.") },
            confirmButton = {
                TextButton(onClick = {
                    save(Actions.DEFAULTS + actions.filter { !Actions.isBuiltIn(it.id) })
                    restoring = false
                }) { Text("Restore") }
            },
            dismissButton = { TextButton(onClick = { restoring = false }) { Text("Cancel") } },
        )
    }
}

@Composable
private fun AddDialog(
    title: String,
    nameLabel: String,
    namePlaceholder: String,
    withPrompt: Boolean,
    onDismiss: () -> Unit,
    onAdd: (String, String) -> Unit,
) {
    var name by remember { mutableStateOf("") }
    var prompt by remember { mutableStateOf("") }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(title) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                OutlinedTextField(
                    value = name,
                    onValueChange = { name = it },
                    label = { Text(nameLabel) },
                    placeholder = { Text(namePlaceholder) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                if (withPrompt) {
                    OutlinedTextField(
                        value = prompt,
                        onValueChange = { prompt = it },
                        label = { Text("Prompt") },
                        placeholder = { Text("What should the AI do with the text? End with “Only return the result.”") },
                        minLines = 4,
                        maxLines = 10,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    Muted("Your text is added after the prompt when the action runs.")
                }
            }
        },
        confirmButton = {
            TextButton(
                enabled = name.isNotBlank() && (!withPrompt || prompt.isNotBlank()),
                onClick = { onAdd(name.trim(), prompt.trim()) },
            ) { Text("Add") }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Cancel") } },
    )
}
